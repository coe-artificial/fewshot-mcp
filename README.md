# FewShot MCP

A lightweight **Model Context Protocol (MCP)** server that serves pre-generated
few-shot coding patterns into an autonomous coding agent's working memory, pulled
by technical keyword at query time.

Two implementations are maintained in separate sub-projects:

| Sub-project | Stack | Embedded DB | Search |
|-------------|-------|-------------|--------|
| [`python/`](python/) | Python 3.12+, FastMCP v1 | [LanceDB](https://lancedb.com) (Tantivy FTS) | BM25 |
| [`dotnet/`](dotnet/) | .NET 10, custom JSON-RPC | SQLite FTS5 with Porter stemming | BM25 |

## Multi-language routing

Both tools currently support **four languages**: `.net`, `python`, `rust`, and
`typescript`. Each query selects its knowledge base from the optional
`language` argument when it carries a supported value, otherwise from exactly
**one** language identifier among the `keywords`. Clients may use either form;
`language` wins when both are present:

```json
{"keywords": ["asyncio", "await"], "language": "python"}   // language argument
{"keywords": ["python", "asyncio", "await"]}               // keyword token
```

The `language` value also accepts the common spellings `C#`, `.NET`, `py`, `ts`,
and `rs`. An unrecognized value (e.g. `java`) is not an error: the server falls
back to the keyword scan, exactly as if the argument had been omitted.

| Language     | LanceDB table (Python) | SQLite database (.NET) |
|--------------|------------------------|------------------------|
| `.net`       | `dotnet_patterns`      | `dotnet.db`            |
| `python`     | `python_patterns`      | `python.db`            |
| `rust`       | `rust_patterns`        | `rust.db`              |
| `typescript` | `typescript_patterns`  | `typescript.db`        |

The routing token is stripped from the BM25 query so it does not dilute
relevance. If neither a recognized `language` value nor a keyword token is
present, the query defaults to `.net` (backward compatible). The routing
rules, names, and labels live in one canonical place per stack —
`python/languages.py` (Python) and `dotnet/src/FewShot.Core/Routing/LanguageRouter.cs`
(.NET) — and are kept identical. Ingestion is unchanged: point the existing
ingest CLI at the target `{language}.db` / table for each language.

The manual CLI (used by the oh-my-pi `fewshot-patterns` wrapper) accepts those
same tool arguments as JSON, so the agent's `language` key reaches the app
unchanged:

```powershell
# .NET
FewShot.Standalone.exe -b <data-dir> --json '{"keywords":["asyncio","await"],"language":"python"}'

# Python
python python/standalone.py --json '{"keywords":["asyncio","await"],"language":"python"}'
```

## Optimal Search & Selection Architecture

Both the Python (LanceDB) and C#/.NET (SQLite FTS5) implementations employ a three-stage retrieval and selection engine engineered to maximize relevance, surface code-level APIs, and prevent duplicate results:

```
[User Keywords]
       │
       ▼
1. Intelligent Token Decomposition & Expansion
   • Splits on '.', '/', '-', '_' and PascalCase/camelCase boundaries
     (e.g., "CommunityToolkit.Mvvm" ──► ["CommunityToolkit", "Mvvm", "Community", "Toolkit"])
   • Filters low-signal stop words ("async", "task", "void", "public", "enter", "exit", "modifier")
       │
       ▼
2. Two-Tiered Selection Engine
   ┌────────────────────────────────────────────────────────────────────────┐
   │ Tier 1: High-Precision Conjunction (AND Logic)                         │
   │  • Queries up to 4 distinctive content terms joined with AND           │
   │  • Directly surfaces documents satisfying the user's composite intent  │
   └────────────────────────────────────────────────────────────────────────┘
                       │ If unique matches < limit
                       ▼
   ┌────────────────────────────────────────────────────────────────────────┐
   │ Tier 2: Column-Weighted Disjunction (Dual-Column BM25)                 │
   │  • .NET: SELECT ... bm25(table, 10.0, 1.0)                             │
   │    Searches both columns with 10x weight on keywords, 1x on output     │
   │  • Python: Tantivy disjunction across all decomposed sub-tokens        │
   └────────────────────────────────────────────────────────────────────────┘
       │
       ▼
3. Structural Template Deduplication & Diversity Filtering
   • Normalizes template signatures (collapses domain variations such as
     "orders surface", "documents surface", "case 1..10", "scenario-42..49")
   • Ensures every returned slot represents a distinct architectural pattern
       │
       ▼
[High-Quality, Diverse Reference Patterns]
```

### Key Improvements Over Previous Design:

1. **Dual-Column Search (Finding APIs in Output)**:
   In SQLite FTS5, searches query both `keywords` and `output` using `bm25("{tableName}", 10.0, 1.0)`. Specific class names, packages, or methods (e.g. `CommunityToolkit`, `BaseModel`, `SqliteConnection`) that appear in code samples are now retrieved even if omitted from raw keyword tags.
2. **Intelligent Token Expansion**:
   Compound technical terms (e.g. `Microsoft.UI.Input.KeyEventArgs`, `pydantic.BaseModel`) are split into sub-tokens while preserving the full token, avoiding rigid phrase query failures across punctuation.
3. **Two-Tiered AND/OR Execution**:
   High-precision `AND` queries run first for multi-keyword queries, preventing rare accidental single-term matches (e.g. Dapper matching `command`) from dominating the top positions.
4. **Template Deduplication**:
   Synthetic clone variants sharing the same code/narrative skeleton are collapsed, preventing 8–10 identical copies of one pattern from crowding out diverse solutions.

---

## Installation

Run `install.ps1` at the repository root to set up everything end-to-end:

```powershell
# Interactive mode — pick runtime + install target
powershell -ExecutionPolicy Bypass -File install.ps1
```

The script walks through:

| Step | What it does |
|------|-------------|
| 1. Runtime | Choose `.NET` or `Python` (or supply via `Mode`) |
| 2. Dependency | Verify `dotnet` SDK or `uv` is present |
| 3. Datasets | Download (or verify) `*.jsonl` source files in `data/` |
| 4. Build | Publish .NET apps or create Python uv venv |
| 5. Databases | Build per-language stores (SQLite for .NET, LanceDB for Python) |
| 6. Install mode | Choose **MCP** (JSON-RPC server) or **oh-my-pi** (custom tool + rules) |
| 7–8. Configure | Print JSON config or copy wrapper + rules into `%USERPROFILE%\.omp` |

### Command-line modes

| Mode flag | What runs |
|-----------|-----------|
| `net-mcp` | .NET build + DBs → MCP config |
| `net-ohmypi` | .NET build + DBs → oh-my-pi tool + rules |
| `python-mcp` | Python venv + DBs → MCP config |
| `python-ohmypi` | Python venv → oh-my-pi wrapper + rules |

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1 -Mode net-mcp
```

### Manual setup

**Dataset files** — place `dotnet-patterns.jsonl`, `python-patterns.jsonl`, and
`typescript-patterns.jsonl` in the `data/` folder at the repo root.

**Python** — the LanceDB tables are built to `python/data/lancedb/`:

```bash
cd python
uv sync
uv run python dbcreate.py --input-file ../data/dotnet-patterns.jsonl --db-path data/lancedb --table-name dotnet_patterns
uv run python dbcreate.py --input-file ../data/python-patterns.jsonl   --db-path data/lancedb --table-name python_patterns
uv run python dbcreate.py --input-file ../data/typescript-patterns.jsonl --db-path data/lancedb --table-name typescript_patterns
```

**.NET** — publish and build SQLite databases to `data/db/`:

```powershell
cd dotnet
dotnet restore
dotnet publish -c Release
dotnet publish src/FewShot.Server/FewShot.Server.csproj -c Release -o publish/server
dotnet publish src/FewShot.Standalone/FewShot.Standalone.csproj -c Release -o publish/standalone
dotnet publish src/FewShot.DbCreate/FewShot.DbCreate.csproj    -c Release -o publish/dbcreate

foreach ($lang in @('dotnet','python','typescript')) {
    & ./publish/dbcreate/FewShot.DbCreate.exe --input-file ../data/$lang-patterns.jsonl --db-path ../data/db/$lang.db --table-name $lang_patterns
    # Distribute DBs into each published app folder
    Copy-Item ../data/db/$lang.db -Destination ./publish/server -Force
    Copy-Item ../data/db/$lang.db -Destination ./publish/standalone -Force
    Copy-Item ../data/db/$lang.db -Destination ./publish/dbcreate -Force
}
```

---

## Python Implementation (`python/`)

### Stack

- **Python** 3.12+ managed via `uv`
- **MCP**: `FastMCP` (`from mcp.server.fastmcp import FastMCP`) — v1 SDK line
- **Embedded DB**: `lancedb>=0.17.0` (zero external services)
- **Search**: LanceDB Tantivy FTS (BM25) on the `keywords` column
- **Serialization**: `pyarrow`, `pydantic v2`

### Layout

```
python/
├── server.py                  # FastMCP STDIO server
├── dbcreate.py                # build LanceDB table + FTS index from raw JSONL
├── standalone.py              # CLI standalone query runner for LanceDB
├── languages.py               # canonical multi-language routing (tables/labels)
├── tests/
│   └── test_search.py         # Python test suite
├── pyproject.toml             # project dependencies
└── uv.lock
```

### Quick start

```bash
# 1. Synchronize the environment
cd python
uv sync

# 2. Build the database and Tantivy index (one table per language)
uv run python dbcreate.py --input-file ../data/dotnet-patterns.jsonl --table-name dotnet_patterns
uv run python dbcreate.py --input-file ../data/python-patterns.jsonl  --table-name python_patterns
uv run python dbcreate.py --input-file ../data/typescript-patterns.jsonl --table-name typescript_patterns

# 3. Test the server interactively via the MCP Inspector
uv run mcp dev server.py

# 4. Run manual query check from arguments (a language token or --json `language` routes)
uv run python standalone.py --json '{"keywords":["asyncio","await"],"language":"python"}'
uv run python standalone.py python asyncio await        # token in the keywords
uv run python standalone.py span trytohexstring net10   # no language -> defaults to dotnet
```

### DbCreate CLI

| Argument        | Default            | Meaning                           |
|-----------------|--------------------|-----------------------------------|
| `--input-file`  | *(required)*       | Raw `.jsonl` to ingest            |
| `--db-path`     | `data/lancedb`     | Directory for the LanceDB database |
| `--table-name`  | *(required)*       | LanceDB table name                |

DbCreate reads each raw line as-is, strips commas from the `keywords` field,
stores `keywords` + `output`, and creates the FTS (Tantivy/BM25) index:

```python
from lancedb.index import FTS

table.create_index("keywords", config=FTS(language="English", stem=True), replace=True)
```

Table creation uses `mode="overwrite"`, so re-running is idempotent.

### Server tool: `get_dotnet_patterns`

- `keywords`: `list[str]` (required) — the step's technical core, e.g.
  `["span", "trytohexstring"]`, `["asyncio", "await"]`, or `["signals"]`.
- `language`: `str` (optional) — the knowledge base: `.net`, `python`,
  or `typescript`; common spellings (`C#`, `.NET`, `py`, `ts`) are accepted.
  Wins over a language token in `keywords`; when omitted or unrecognized the
  keywords are scanned instead.

Either source selects the LanceDB table (`{language}_patterns`); a language
token inside `keywords` is removed from the query, and the remaining terms are
normalized to space-separated terms for Tantivy, then queried with:

```python
table.search(query, query_type="fts").limit(8).to_list()
```

Matching records are returned with each `output` under a
`## Reference Pattern [Match n]` heading, separated by `---` dividers. If
nothing matches, a fallback string is returned instead of an empty result.

`stdout` is reserved for MCP JSON-RPC; all logging goes to `stderr`.

### Agent-facing guidance

The server pushes usage guidance at both levels a client sees on startup:

- **Init level (`initialize` response `instructions`)**: a mandatory usage
  protocol telling the agent to call `get_dotnet_patterns` at every
  reasoning/planning/coding step, with keyword-construction guidance, and how
  to handle the no-match fallback.
- **Tool level (`tools/list`)**: a rich `description` (when to call, input
  normalization, output format), a human-readable `title`, and annotations
  `readOnlyHint: true` / `idempotentHint: true` so clients can treat the
  lookup as a safe read-only cache to consult freely.

### Registering the Python server

Add to your MCP client configuration (e.g. `claude_desktop_config.json`):

```json
{
  "mcpServers": {
    "fewshot": {
      "command": "C:/path/to/python/.venv/Scripts/python.exe",
      "args": ["C:/path/to/FewShotMCP/python/server.py"],
      "env": {}
    }
  }
}
```

Or use `uv run` directly:

```json
{
  "mcpServers": {
    "fewshot": {
      "command": "uv",
      "args": ["--directory", "C:/path/to/FewShotMCP/python", "run", "python", "server.py"],
      "env": {}
    }
  }
}
```

---

## C# / .NET 10 Implementation (`dotnet/`)

The project includes a pure C# / .NET 10 rewrite of both tools using **SQLite FTS5**
with Porter stemming and BM25 ranking (`Microsoft.Data.Sqlite 10.0.14`) as the embedded
database instead of LanceDB. The server selects the `{language}.db` file for each request
from the `language` tool argument when supported, else from the language token in
`keywords` (`dotnet.db`, `python.db`, `typescript.db`).

### Project Layout

```
dotnet/
├── FewShotMCP.slnx                      # .NET 10 solution
├── build-dotnet.ps1                     # build & publish C# apps (legacy)
├── src/
│   ├── FewShot.Core/                    # FTS5 database, BM25 formatter, models, LanguageRouter
│   ├── FewShot.DbCreate/                # CLI tool to build SQLite databases
│   ├── FewShot.Server/                  # MCP STDIO JSON-RPC 2.0 server
│   └── FewShot.Standalone/              # CLI manual query runner
└── tests/
    └── FewShot.Tests/                   # xUnit test suite
```

Published apps live in `dotnet/publish/{server,standalone,dbcreate}/`.
SQLite databases are copied into each publish folder so they load from the
running location by default.

### Quick start (.NET 10)

```powershell
cd dotnet

# 1. Restore and publish
dotnet restore
dotnet publish -c Release --nologo -v quiet
dotnet publish src/FewShot.Server/FewShot.Server.csproj -c Release -o publish/server
dotnet publish src/FewShot.Standalone/FewShot.Standalone.csproj -c Release -o publish/standalone
dotnet publish src/FewShot.DbCreate/FewShot.DbCreate.csproj    -c Release -o publish/dbcreate

# 2. Run the test suite
dotnet test FewShotMCP.slnx

# 3. Build per-language databases and distribute them
foreach ($lang in @('dotnet','python','typescript')) {
    & ./publish/dbcreate/FewShot.DbCreate.exe --input-file ../data/$lang-patterns.jsonl --db-path ../data/db/$lang.db --table-name $lang_patterns
    Copy-Item ../data/db/$lang.db -Destination ./publish/server -Force
    Copy-Item ../data/db/$lang.db -Destination ./publish/standalone -Force
}

# 4. Run manual query check
dotnet publish/src/standalone/FewShot.Standalone.exe --json '{"keywords":["asyncio","await"],"language":"python"}'

# 5. Run the MCP server (STDIO)
dotnet publish/src/server/FewShot.Server.exe
```

### Registering the .NET 10 Server

In your MCP client configuration (e.g. `claude_desktop_config.json`):

```json
{
  "mcpServers": {
    "fewshot": {
      "command": "C:/path/to/FewShotMCP/dotnet/publish/server/FewShot.Server.exe",
      "args": [],
      "env": {}
    }
  }
}
```

The `{language}.db` files are copied into the server publish folder by the build
process, so the server loads them from its running location by default. No
`--data-dir` argument is needed.

Add `"--data-dir", "<path>"` only if you want the server to read databases from a
different folder than the one the executable lives in.
