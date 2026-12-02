from __future__ import annotations

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent.parent))

import languages
import manual


def test_token_extraction_and_camel_case_split():
    all_terms = languages.extract_all_terms(["CommunityToolkit.Mvvm", "RelayCommand"])
    assert "CommunityToolkit" in all_terms
    assert "Mvvm" in all_terms
    assert "Community" in all_terms
    assert "Toolkit" in all_terms
    assert "Relay" in all_terms
    assert "Command" in all_terms


def test_content_terms_filtering():
    content_terms = languages.extract_content_terms(
        ["CommunityToolkit.Mvvm", "RelayCommand", "async", "task", "void"]
    )
    lowered = [t.lower() for t in content_terms]
    assert "async" not in lowered
    assert "task" not in lowered
    assert "void" not in lowered
    assert "CommunityToolkit" in content_terms


def test_template_signature_normalization():
    sig1 = languages.normalize_template_signature(
        "The orders surface uses commands scenario 2 to enforce a concrete WinUI invariant. Extra long line..."
    )
    sig2 = languages.normalize_template_signature(
        "The documents surface uses commands scenario 2 to enforce a concrete WinUI invariant. Extra long line..."
    )
    assert sig1 == sig2


def test_resolve_language_explicit_value_wins_over_keywords():
    assert languages.resolve_language("python", ["dotnet", "span"]) == "python"
    assert languages.resolve_language("rust", ["typescript", "signals"]) == "rust"


def test_resolve_language_accepts_common_spellings():
    assert languages.resolve_language("C#", []) == "dotnet"
    assert languages.resolve_language(".NET", ["span"]) == "dotnet"
    assert languages.resolve_language("py", []) == "python"
    assert languages.resolve_language("ts", []) == "typescript"
    assert languages.resolve_language("RS", []) == "rust"
    assert languages.resolve_language(\" ts \", []) == \"typescript\"


def test_resolve_language_falls_back_to_keyword_token():
    assert languages.resolve_language(None, ["python", "asyncio"]) == "python"
    assert languages.resolve_language(None, ["span"]) == languages.DEFAULT_LANGUAGE
    assert languages.resolve_language("java", ["rust", "trait"]) == "rust"
    assert languages.normalize_language("java") is None
    assert languages.normalize_language("") is None
    assert languages.normalize_language(None) is None


def test_manual_json_arguments_parsing():
    keywords, language = manual.json_arguments(
        '{"keywords": ["asyncio", "await"], "language": "python"}'
    )
    assert keywords == ["asyncio", "await"]
    assert language == "python"

    # A full tools/call params envelope is unwrapped to its arguments object.
    keywords, language = manual.json_arguments(
        '{"name": "get_dotnet_patterns", "arguments": {"keywords": ["signals"], "language": "typescript"}}'
    )
    assert keywords == ["signals"]
    assert language == \"typescript\"

    # Without a language key the keywords alone decide the knowledge base.
    keywords, language = manual.json_arguments('{"keywords": ["python", "asyncio"]}')
    assert keywords == ["python", "asyncio"]
    assert language is None


def test_manual_json_arguments_rejects_bad_payloads():
    for payload in ('not json', "[]", '{"keywords": 5}', '{"language": 3}'):
        try:
            manual.json_arguments(payload)
        except ValueError:
            continue
        raise AssertionError(f"expected ValueError for payload: {payload}")


def test_manual_cli_json_payload_and_cli_keywords_merge():
    args, keywords, language = manual.parse_args(
        manual.create_parser(),
        ["--json", '{"keywords": ["asyncio"], "language": "py"}', "await"],
    )
    assert keywords == ["asyncio", "await"]
    assert language == "py"
    assert languages.resolve_language(language, keywords) == "python"


def test_manual_search_returns_patterns():
    output = manual.get_dotnet_patterns(["HybridCache", "stampede"])
    assert "## Reference Pattern [Match 1]" in output
    assert "HybridCache" in output


if __name__ == "__main__":
    test_token_extraction_and_camel_case_split()
    test_content_terms_filtering()
    test_template_signature_normalization()
    test_resolve_language_explicit_value_wins_over_keywords()
    test_resolve_language_accepts_common_spellings()
    test_resolve_language_falls_back_to_keyword_token()
    test_manual_json_arguments_parsing()
    test_manual_json_arguments_rejects_bad_payloads()
    test_manual_cli_json_payload_and_cli_keywords_merge()
    test_manual_search_returns_patterns()
    print("All python tests passed successfully!")
