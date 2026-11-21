"""CLI tool for querying multi-language few-shot patterns from LanceDB.

Reads technical keywords from arguments (positional, -k/--keywords, or a
--json payload holding the tool arguments), routes the query to a language's
knowledge base -- the LanceDB table `{language}_patterns` -- from the payload's
`language` value when supported, else from a language identifier token
(dotnet, python, rust, angular, or typescript) among the keywords, queries that
table using Tantivy full-text search, and prints matching reference patterns to
standard output. With neither, dotnet is the default. See the shared
`languages` module for the routing rules.
"""

from __future__ import annotations

import argparse
import json
import logging
import sys

import lancedb

import languages

logging.basicConfig(
    stream=sys.stderr,
    level=logging.INFO,
    format="%(asctime)s %(levelname)s %(name)s: %(message)s",
)
log = logging.getLogger("dotnet-mcp-icl.standalone")

DB_PATH = "./data/lancedb"

_table = None
_cached_db_path: str | None = None
_cached_table_name: str | None = None


def _get_table(
    db_path: str = DB_PATH,
    table_name: str = languages.table_name(languages.DEFAULT_LANGUAGE),
):
    """Open (once per path/table) and return the LanceDB table."""
    global _table, _cached_db_path, _cached_table_name
    if _table is None or _cached_db_path != db_path or _cached_table_name != table_name:
        db = lancedb.connect(db_path)
        _table = db.open_table(table_name)
        _cached_db_path = db_path
        _cached_table_name = table_name
        log.info("Opened LanceDB table '%s' at %s", table_name, db_path)
    return _table


def get_dotnet_patterns(
    keywords: list[str],
    language: str | None = None,
    db_path: str = DB_PATH,
    table_name: str | None = None,
    limit: int = 8,
) -> str:
    """Retrieve production-grade multi-language few-shot reference patterns by keyword.

    Use this tool at EVERY reasoning, planning, and coding step involving
    dotnet (C#/.NET 10), python, rust, angular, or typescript: call it before
    writing any code, before finalizing a plan, and to validate each
    implementation choice. It injects ready-to-use reference patterns into
    working memory so code follows known-good idioms for the routed language
    instead of guesses. The knowledge base is selected by ``language`` when it
    is a supported value, else by a language identifier token in ``keywords``
    (defaulting to dotnet); an explicit ``table_name`` overrides that routing.

    Args:
        keywords: The step's technical core as a list of terms, e.g.
            ["asyncio", "await"] or ["trytohexstring", "span"]. A language
            identifier token is dropped from the search query.
        language: Optional knowledge base selector -- "dotnet", "python",
            "rust", "angular", or "typescript", plus common spellings such as
            "C#", ".NET", "py", "ts", "rs". Wins over a language identifier in
            ``keywords``; when omitted or unrecognized the language is read from
            the keywords and defaults to dotnet.
        db_path: Path to the LanceDB database directory.
        table_name: LanceDB table name; when None (default), routed from the
            resolved language (e.g. python_patterns).
        limit: Maximum number of matches to retrieve.

    Returns:
        Matching `output` bodies under "## Reference Pattern [Match n]"
        headings, separated by markdown "---" dividers; or the clear fallback
        "No matching {language label} patterns found for keywords: {keywords}".
    """
    lang = languages.resolve_language(language, keywords)
    resolved_table = table_name or languages.table_name(lang)
    content_terms = languages.extract_content_terms(keywords)
    all_terms = languages.extract_all_terms(keywords)

    if not all_terms:
        return (
            f"No matching {languages.language_label(lang)} patterns found "
            f"for keywords: {keywords}"
        )

    table = _get_table(db_path, resolved_table)
    results: list[dict[str, str]] = []
    seen_signatures: set[str] = set()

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
        except Exception as ex:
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
        except Exception as ex:
            log.warning("FTS search error: %s", ex)

    if not results:
        return (
            f"No matching {languages.language_label(lang)} patterns found "
            f"for keywords: {keywords}"
        )

    sections = [
        f"## Reference Pattern [Match {idx}]\n\n{record['output']}"
        for idx, record in enumerate(results, start=1)
    ]
    return "\n\n---\n\n".join(sections)


def create_parser() -> argparse.ArgumentParser:
    """Create the command line argument parser for manual pattern querying."""
    parser = argparse.ArgumentParser(
        prog="standalone.py",
        description='Query multi-language few-shot reference patterns from LanceDB by keywords. Pass --json with the tool arguments ({"keywords": [...], "language": "python"}) to select the knowledge base by language; otherwise a language token among the keywords selects it, and dotnet is the default.',
    )
    parser.add_argument(
        "positional_keywords",
        nargs="*",
        metavar="KEYWORD",
        help="Technical keywords to search for (e.g. asyncio await, or trytohexstring span), optionally with a language token (e.g. python asyncio await)",
    )
    parser.add_argument(
        "-k",
        "--keywords",
        dest="flag_keywords",
        nargs="+",
        metavar="KEYWORD",
        help="Explicit keyword list option (e.g. -k span trytohexstring)",
    )
    parser.add_argument(
        "-d",
        "--db-path",
        type=str,
        default=DB_PATH,
        help=f"Path to LanceDB database directory (default: {DB_PATH})",
    )
    parser.add_argument(
        "--json",
        dest="json_payload",
        type=str,
        default=None,
        metavar="PAYLOAD",
        help="Tool arguments as JSON, the same shape an MCP client sends: "
        '{"keywords": ["asyncio", "await"], "language": "python"}. '
        "`language` selects the knowledge base; when absent (or not a supported "
        "language) it is read from a language token in `keywords`.",
    )
    parser.add_argument(
        "-t",
        "--table-name",
        type=str,
        default=None,
        help="LanceDB table name (default: routed from the language token in keywords, e.g. python_patterns)",
    )
    parser.add_argument(
        "-l",
        "--limit",
        type=int,
        default=8,
        help="Maximum number of pattern matches to retrieve (default: 8)",
    )
    return parser


def json_arguments(payload: str) -> tuple[list[str], str | None]:
    """Extract raw keyword strings and an optional language from a tool-arguments JSON payload.

    Accepts the arguments object itself (``{"keywords": [...], "language": "python"}``)
    or a full ``tools/call`` params envelope carrying it under ``arguments`` -- the
    same shape an MCP client sends to this tool.

    Raises:
        ValueError: when the payload is not valid JSON or has an unusable shape.
    """
    try:
        data = json.loads(payload)
    except json.JSONDecodeError as ex:
        raise ValueError(f"Invalid --json payload: {ex}") from ex

    if not isinstance(data, dict):
        raise ValueError(
            "Invalid --json payload: expected an object such as "
            '{"keywords": ["asyncio"], "language": "python"}.'
        )

    arguments = data.get("arguments")
    if isinstance(arguments, dict):
        data = arguments

    raw_keywords = data.get("keywords")
    keywords: list[str] = []
    if isinstance(raw_keywords, str):
        keywords.append(raw_keywords)
    elif isinstance(raw_keywords, list):
        keywords.extend(item for item in raw_keywords if isinstance(item, str))
    elif raw_keywords is not None:
        raise ValueError(
            "Invalid --json payload: 'keywords' must be a list of strings or a string."
        )

    language = data.get("language")
    if language is not None and not isinstance(language, str):
        raise ValueError("Invalid --json payload: 'language' must be a string.")

    return keywords, language


def parse_args(
    parser: argparse.ArgumentParser,
    argv: list[str] | None = None,
) -> tuple[argparse.Namespace, list[str], str | None]:
    """Parse CLI arguments and extract normalized keywords plus an optional language."""
    args = parser.parse_args(argv)

    raw_keywords: list[str] = []
    language: str | None = None
    if args.json_payload:
        json_keywords, language = json_arguments(args.json_payload)
        raw_keywords.extend(json_keywords)
    if args.positional_keywords:
        raw_keywords.extend(args.positional_keywords)
    if args.flag_keywords:
        raw_keywords.extend(args.flag_keywords)

    keywords: list[str] = []
    for item in raw_keywords:
        tokens = [t.strip() for t in item.replace(",", " ").split() if t.strip()]
        keywords.extend(tokens)

    return args, keywords, language


def main(argv: list[str] | None = None) -> int:
    parser = create_parser()
    try:
        args, keywords, language = parse_args(parser, argv)
    except ValueError as ex:
        sys.stderr.write(f"Error: {ex}\n")
        return 1

    if not keywords:
        sys.stderr.write("Error: No search keywords provided.\n\n")
        parser.print_help(sys.stderr)
        return 1

    try:
        output = get_dotnet_patterns(
            keywords=keywords,
            language=language,
            db_path=args.db_path,
            table_name=args.table_name,
            limit=args.limit,
        )
        print(output)
        return 0
    except Exception as ex:
        sys.stderr.write(f"Error executing pattern search: {ex}\n")
        return 1


if __name__ == "__main__":
    sys.exit(main())
