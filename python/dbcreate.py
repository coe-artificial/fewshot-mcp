"""DbCreate a raw dotnet patterns .jsonl file into LanceDB with a Tantivy FTS index.

Reads raw lines as-is (only stripping commas from the `keywords` field), writes
the `keywords` and `output` columns into a LanceDB table, and builds a full-text
search index over `keywords`.

Example:
    uv run python dbcreate.py --input-file ./data/dotnet_patterns.jsonl
"""

from __future__ import annotations

import argparse
import json
import logging
import sys
from pathlib import Path

import lancedb

logging.basicConfig(
    stream=sys.stderr, level=logging.INFO, format="%(levelname)s: %(message)s"
)
log = logging.getLogger("dotnet-mcp-icl.dbcreate")

DEFAULT_INPUT = Path("./data/dotnet_patterns.jsonl")
DEFAULT_DB_PATH = Path("./data/lancedb")
DEFAULT_TABLE_NAME = "dotnet_patterns"


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="DbCreate dotnet patterns JSONL into LanceDB"
    )
    parser.add_argument(
        "--input-file",
        type=Path,
        default=DEFAULT_INPUT,
        help="Path to raw .jsonl input",
    )
    parser.add_argument(
        "--db-path",
        type=Path,
        default=DEFAULT_DB_PATH,
        help="Directory for the LanceDB database",
    )
    parser.add_argument(
        "--table-name", type=str, default=DEFAULT_TABLE_NAME, help="LanceDB table name"
    )
    return parser.parse_args()


def load_records(input_file: Path) -> list[dict[str, str]]:
    """Parse raw JSONL, dropping commas from the `keywords` field.

    Each line is expected to contain at least `keywords` (a comma-separated
    string) and `output` (combined explanation + code block). Other fields are
    ignored so the raw file needs no preprocessing.
    """
    if not input_file.is_file():
        raise FileNotFoundError(f"Input file not found: {input_file}")

    records: list[dict[str, str]] = []
    with input_file.open("r", encoding="utf-8") as fh:
        for line_no, line in enumerate(fh, start=1):
            line = line.strip()
            if not line:
                continue
            try:
                obj = json.loads(line)
            except json.JSONDecodeError as exc:
                log.warning("Skipping malformed line %d: %s", line_no, exc)
                continue
            keywords = obj.get("keywords")
            output = obj.get("output")
            if not isinstance(keywords, str) or not isinstance(output, str):
                log.warning(
                    "Skipping line %d: missing string `keywords`/`output`", line_no
                )
                continue
            records.append({"keywords": keywords.replace(",", " "), "output": output})

    log.info("Parsed %d records from %s", len(records), input_file)
    return records


def main() -> int:
    args = parse_args()

    records = load_records(args.input_file)
    db = lancedb.connect(str(args.db_path))

    # mode="overwrite" makes repeated runs idempotent.
    table = db.create_table(args.table_name, data=records, mode="overwrite")

    # Full-text (Tantivy/BM25) index over `keywords`.
    # lancedb >=0.25 deprecated create_fts_index() in favor of create_index() with
    # config=FTS(); en_stem -> English with stemming enabled. replace=True makes
    # re-running dbcreateion rebuild the index safely.
    from lancedb.index import FTS

    table.create_index(
        "keywords",
        config=FTS(language="English", stem=True),
        replace=True,
    )

    log.info(
        "Wrote %d rows to table '%s' at %s (FTS index on `keywords`)",
        len(records),
        args.table_name,
        args.db_path,
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
