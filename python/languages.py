"""Canonical multi-language routing shared by ``server.py`` and ``manual.py``.

Every query tool routes a request to exactly one knowledge base -- a LanceDB
*table* -- from one of two sources, in this order:

1. the optional ``language`` argument, when it carries a recognized value (see
   :data:`LANGUAGE_ALIASES`, which also accepts spellings such as ``C#`` or
   ``ts``);
2. otherwise, the first language identifier token among the caller-supplied
   keywords (one of :data:`LANGUAGES`).

When neither is present the request defaults to ``dotnet`` for backward
compatibility. Callers should use one of the two, not both.

The identifiers, table-name scheme, display labels, and detection rules here
MUST stay identical to the C# ``FewShot.Core.Routing.LanguageRouter``
so the Python (LanceDB) and .NET (SQLite) servers route identically.
"""

from __future__ import annotations

import re

# Canonical, ordered language identifiers. The keyword contract requires the
# caller to include exactly one of these in every query.
LANGUAGES: tuple[str, ...] = ("dotnet", "python", "rust", "angular", "typescript")

# Routed-to when no recognized language identifier is present in the keywords.
DEFAULT_LANGUAGE: str = "dotnet"

# Spellings accepted for the optional ``language`` tool argument, mapped to the
# canonical identifier. Callers that pass the language explicitly often write it
# the way the language is commonly named ("C#", ".NET", "ts") instead of the
# routing token, so those spellings are normalized before routing.
LANGUAGE_ALIASES: dict[str, str] = {
    "dotnet": "dotnet",
    ".net": "dotnet",
    "net": "dotnet",
    "net10": "dotnet",
    "dotnet10": "dotnet",
    "c#": "dotnet",
    "csharp": "dotnet",
    "c-sharp": "dotnet",
    "python": "python",
    "py": "python",
    "python3": "python",
    "rust": "rust",
    "rs": "rust",
    "angular": "angular",
    "typescript": "typescript",
    "ts": "typescript",
}

# Human-readable labels used in tool output and no-match fallbacks.
LABELS: dict[str, str] = {
    "dotnet": "C#/.NET 10",
    "python": "Python",
    "rust": "Rust",
    "angular": "Angular",
    "typescript": "TypeScript",
}

# Words split into pure alphanumeric tokens before matching a language name, so
# terms like "c#-rust-async" route on the "rust" token while "trust" (a single
# token) does NOT falsely match "rust".
_TOKEN_RE = re.compile(r"[A-Za-z0-9]+")
_CAMEL_RE = re.compile(r"[A-Z]?[a-z]+|[A-Z]+(?=[A-Z][a-z]|\d|\W|$)|[0-9]+")

_TEMPLATE_VARIANT_RE = re.compile(r"\b(?:case|scenario|variant)\s*[-_]?\s*\d+\b", re.I)
_SURFACE_DOMAIN_RE = re.compile(
    r"\b(?:orders|documents|telemetry|profiles|inbox|payments|reports|settings|search|devices)\b",
    re.I,
)
_VIEWMODEL_NUM_RE = re.compile(r"ViewModel\d+", re.I)
_CASE_NUM_RE = re.compile(r"Case\d+", re.I)

STOP_WORDS: frozenset[str] = frozenset(
    {
        "async",
        "task",
        "void",
        "public",
        "private",
        "internal",
        "protected",
        "class",
        "struct",
        "record",
        "interface",
        "enum",
        "get",
        "set",
        "enter",
        "exit",
        "modified",
        "modifier",
        "event",
        "handling",
        "method",
        "type",
        "code",
        "data",
        "net10",
        "dotnet10",
    }
)


def detect_language(keywords: list[str]) -> str:
    """Return the first recognized language identifier found across ``keywords``.

    Matching is case-insensitive and token-based (see :data:`_TOKEN_RE`). When
    no language identifier is present, :data:`DEFAULT_LANGUAGE` is returned so
    dotnet-only callers keep working unchanged.
    """
    for keyword in keywords:
        for token in _TOKEN_RE.findall(str(keyword)):
            lowered = token.lower()
            if lowered in LABELS:
                return lowered
    return DEFAULT_LANGUAGE


def normalize_language(language: str | None) -> str | None:
    """Return the canonical identifier for an explicit language value.

    Returns ``None`` when the value is empty or is not a recognized language, so
    the caller can fall back to keyword detection instead of silently routing an
    unknown value to :data:`DEFAULT_LANGUAGE`.
    """
    if not language:
        return None
    return LANGUAGE_ALIASES.get(str(language).strip().lower())


def resolve_language(language: str | None, keywords: list[str]) -> str:
    """Return the language a query routes to.

    The optional ``language`` argument wins when it carries a recognized value;
    an absent or unrecognized value falls back to :func:`detect_language`, which
    scans the keywords for a language identifier token.
    """
    explicit = normalize_language(language)
    if explicit is not None:
        return explicit
    return detect_language(keywords)


def table_name(language: str) -> str:
    """Return the LanceDB table name for ``language`` (e.g. ``python_patterns``)."""
    canonical = language.lower()
    if canonical not in LABELS:
        canonical = DEFAULT_LANGUAGE
    return f"{canonical}_patterns"


def language_label(language: str) -> str:
    """Return the display label for ``language`` (falls back to the default)."""
    return LABELS.get(language.lower(), LABELS[DEFAULT_LANGUAGE])


def search_terms(keywords: list[str]) -> list[str]:
    """Return query terms from ``keywords`` with language identifiers removed.

    Splitting on non-alphanumeric boundaries keeps the technical core of the
    query while dropping the ubiquitous routing word (e.g. ``"python"``), which
    would otherwise add a low-IDF term to every BM25 match and hurt precision.
    Also expands compound and camelCase tokens.
    """
    return extract_all_terms(keywords)


def extract_all_terms(keywords: list[str]) -> list[str]:
    """Extract all normalized search terms, including camelCase sub-tokens."""
    terms: list[str] = []
    seen: set[str] = set()
    for keyword in keywords:
        for token in _TOKEN_RE.findall(str(keyword)):
            lowered = token.lower()
            if lowered in LABELS:
                continue
            if lowered not in seen:
                seen.add(lowered)
                terms.append(token)
            # Split PascalCase / camelCase
            camel_parts = _CAMEL_RE.findall(token)
            if len(camel_parts) > 1:
                for cp in camel_parts:
                    cp_lower = cp.lower()
                    if cp_lower not in LABELS and cp_lower not in seen and len(cp) > 1:
                        seen.add(cp_lower)
                        terms.append(cp)
    return terms


def extract_content_terms(keywords: list[str]) -> list[str]:
    """Extract distinct high-signal content terms (filtering stop words), sorted by length."""
    all_terms = extract_all_terms(keywords)
    content = [t for t in all_terms if len(t) >= 3 and t.lower() not in STOP_WORDS]
    content.sort(key=len, reverse=True)
    return content


def normalize_template_signature(output: str) -> str:
    """Normalize pattern output to a template signature to detect synthetic clones."""
    if not output or len(output) < 60:
        return output or ""
    first_line = output.split("\n")[0].strip()
    text = _TEMPLATE_VARIANT_RE.sub("*", first_line)
    text = _SURFACE_DOMAIN_RE.sub("*", text)
    text = _VIEWMODEL_NUM_RE.sub("ViewModel", text)
    text = _CASE_NUM_RE.sub("Case", text)
    return text[:100].lower()
