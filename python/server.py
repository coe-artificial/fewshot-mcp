"""FastMCP server serving multi-language few-shot patterns from LanceDB.

Serves a single `get_dotnet_patterns` tool over STDIO transport. Standard
output is reserved for MCP JSON-RPC; all logging goes to stderr.

Requests are routed to one knowledge base -- a LanceDB table named
`{language}_patterns` -- by the optional `language` argument when it is
supplied, or else by a language identifier token (dotnet, python, rust,
typescript, or typescript) among the keywords; with neither, dotnet is the
default. See the shared `languages` module for the routing rules.

Note: the routed LanceDB table must already exist (see `dbcreate.py`) at first
request; a table that hasn't been created yet yields the no-match fallback rather
than an error.
"""

from __future__ import annotations

import logging
import sys

import lancedb
from mcp.server.fastmcp import FastMCP
from mcp.types import ToolAnnotations

import languages

logging.basicConfig(
    stream=sys.stderr,
    level=logging.INFO,
    format="%(asctime)s %(levelname)s %(name)s: %(message)s",
)
log = logging.getLogger("dotnet-mcp-icl.server")

DB_PATH = "./data/lancedb"

# Init-level directive: returned in the MCP `initialize` response so the agent
# sees, before anything else, that it MUST consult this tool continuously.
INSTRUCTIONS = """You are connected to the dotnet-in-context-learning server, a retrieval-augmented memory of production-grade few-shot reference patterns across C# / .NET 10, Python, Rust, and TypeScript.

MANDATORY USAGE PROTOCOL - follow at EVERY step:
1. CALL get_dotnet_patterns before planning, before writing, and before finalizing any code. Do this once per distinct reasoning/planning/coding step, not once per conversation.
2. CALL get_dotnet_patterns multiple times during reasoning/planning/coding if the step's technical core changes (e.g. new APIs, new library types, new language features, new performance patterns). Each call returns authoritative reference patterns to fold into your plan and code.
3. SELECT THE KNOWLEDGE BASE with the optional `language` argument (preferred) or, failing that, with exactly ONE language identifier among the keywords - one of dotnet, python, rust, typescript, or typescript. When `language` is present it wins; when both are absent the query defaults to dotnet. Then choose the remaining keywords for the step's technical core: relevant library types and APIs, language features, innovations, and concepts (e.g. keywords ["trytohexstring", "span", "utf8"] with language "dotnet", ["asyncio", "await"] with language "python", ["signals"] with language "typescript"). Pass keywords as a list of terms; a language identifier in the list is dropped from the search query.
4. Fold every returned reference pattern into the step's plan and into the final code. Prefer the returned pattern's structure over ungrounded guesses when it matches the step.
5. When a step returns "No matching ... patterns found", proceed with standard language knowledge but record that no reference pattern was found for that step's keywords.

Matches are returned as markdown sections separated by ---. Each contains a prose explanation plus a ready-to-use code block. Treat them as authoritative few-shot context for the routed language."""

mcp = FastMCP(
    "dotnet-in-context-learning",
    instructions=INSTRUCTIONS,
)

# Per-language handles, opened lazily on first request for each routed
# language so startup stays fast while the table is chosen by routing.
_tables: dict[str, object] = {}


def _get_table(language: str):
    """Open (once, cached) the LanceDB table serving ``language``.

    Returns ``None`` when the table is unavailable (e.g. has not been created yet for
    that language), so the tool returns the no-match fallback instead of
    crashing on a first-time query for a brand-new knowledge base.
    """
    if language in _tables:
        return _tables[language]
    try:
        db = lancedb.connect(DB_PATH)
        table = db.open_table(languages.table_name(language))
    except Exception as ex:  # table not created yet for this language  # noqa: BLE001
        log.warning(
            "LanceDB table for '%s' unavailable at %s: %s", language, DB_PATH, ex
        )
        return None
    _tables[language] = table
    log.info("Opened LanceDB table '%s' at %s", languages.table_name(language), DB_PATH)
    return table


def _fallback(language: str, keywords: list[str]) -> str:
    """No-match message naming the routed language's label and the keywords."""
    return (
        f"No matching {languages.language_label(language)} patterns found "
        f"for keywords: {keywords}"
    )


@mcp.tool(
    description="Use this tool at EVERY reasoning, planning, and coding step involving dotnet (C#/.NET 10), python, rust, typescript, or typescript: call it before writing any code, before finalizing a plan, and to validate each implementation choice. Select the knowledge base with the optional `language` argument (dotnet|python|rust|typescript|typescript, or a common spelling such as C#, .NET, ts); when `language` is omitted the server looks for exactly one of those identifiers among the keywords, and defaults to dotnet when neither is present. It injects ready-to-use reference patterns into working memory so code follows known-good idioms (library APIs, language innovations, performance patterns) instead of guesses.",
    title="Multi-language reference pattern lookup",
    annotations=ToolAnnotations(
        readOnlyHint=True,  # pure retrieval, never mutates state
        idempotentHint=True,  # same keywords => same result
    ),
)
def get_dotnet_patterns(
    keywords: list[str],
    language: str | None = None,
) -> str:
    """Retrieve production-grade multi-language few-shot reference patterns by keyword.

    Use this tool at EVERY reasoning, planning, and coding step involving
    dotnet (C#/.NET 10), python, rust, typescript, or typescript: call it before
    writing any code, before finalizing a plan, and to validate each
    implementation choice. It injects ready-to-use reference patterns into
    working memory so code follows known-good idioms for the routed language
    instead of guesses.

    Args:
        keywords: The step's technical core as a list of terms, e.g.
            ["trytohexstring", "span"] or ["asyncio", "await"]. A language
            identifier in the list is dropped from the search query.
        language: Optional knowledge base selector: one of "dotnet", "python",
            "rust", "typescript", or "typescript" (common spellings such as "C#",
            ".NET", "py", "ts", "rs" are accepted). When supplied and
            recognized it wins over any language identifier in ``keywords``;
            when omitted or unrecognized the language is read from the keywords
            and falls back to "dotnet".

    Returns:
        Matching `output` bodies under "## Reference Pattern [Match n]"
        headings, separated by markdown "---" dividers; or the clear fallback
        "No matching {language label} patterns found for keywords: {keywords}".
    """
    lang = languages.resolve_language(language, keywords)
    content_terms = languages.extract_content_terms(keywords)
    all_terms = languages.extract_all_terms(keywords)

    if not all_terms:
        return _fallback(lang, keywords)

    table = _get_table(lang)
    if table is None:
        return _fallback(lang, keywords)

    results: list[dict[str, str]] = []
    seen_signatures: set[str] = set()
    limit = 10

    # Tier 1: High-precision AND query on distinctive content terms
    if len(content_terms) >= 2:
        and_query = " AND ".join(content_terms[:3])
        try:
            tier1_hits = (
                table.search(and_query, query_type="fts").limit(limit * 3).to_list()
            )
            for hit in tier1_hits:
                sig = languages.normalize_template_signature(hit.get("output", ""))
                if sig not in seen_signatures:
                    seen_signatures.add(sig)
                    results.append(hit)
                    if len(results) >= limit:
                        break
        except Exception as ex:  # noqa: BLE001
            log.debug("Tier 1 AND search failed: %s", ex)

    # Tier 2: Disjunction OR search to fill remaining capacity
    if len(results) < limit:
        or_query = " ".join(all_terms)
        try:
            tier2_hits = (
                table.search(or_query, query_type="fts").limit(limit * 4).to_list()
            )
            for hit in tier2_hits:
                sig = languages.normalize_template_signature(hit.get("output", ""))
                if sig not in seen_signatures:
                    seen_signatures.add(sig)
                    results.append(hit)
                    if len(results) >= limit:
                        break
        except Exception as ex:  # noqa: BLE001
            log.warning("FTS search error: %s", ex)

    if not results:
        return _fallback(lang, keywords)

    sections = [
        f"## Reference Pattern [Match {idx}]\n\n{record['output']}"
        for idx, record in enumerate(results, start=1)
    ]
    return "\n\n---\n\n".join(sections)


def main() -> int:
    log.info("Starting dotnet-in-context-learning MCP server (STDIO)")
    mcp.run()  # default transport: stdio
    return 0


if __name__ == "__main__":
    sys.exit(main())
