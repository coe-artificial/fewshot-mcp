// fewshot-wrapper.ts
// Official oh-my-pi custom tool: factory module that exports a default function.
// The factory receives the host API (CustomToolAPI) and returns a tool that executes
// FewShot.Standalone.exe with the -b (base dir) flag and a --json payload holding the
// tool arguments ({ keywords, language }), routing to the per-language database selected by
// `language` when supported, or else by the language token in the keywords.
//
// IMPORTANT: `parameters` MUST be an omptype schema instance (pi.zod / pi.arktype /
// pi.typebox) — NOT a JSON-schema object. A bare `{ type: 'string[]' }` is parsed by
// the validation pipeline as "array root", which clashes with the agent loop that
// always delivers tool arguments as a JSON object. An object schema keyed on
// `keywords` resolves that mismatch.

import type { CustomToolFactory } from "@oh-my-pi/pi-coding-agent";

const EXECUTABLE = '';
const DATA_DIR = '';

const factory: CustomToolFactory = pi => ({
	name: 'fewshot-patterns',
	label: 'Fetch fewshot patterns',
	description:
		'Use this tool at EVERY reasoning, planning, and coding step: call it before writing any code, before finalizing a plan, and to validate each implementation choice. It injects compile-ready reference patterns (BCL APIs, language innovations, performance patterns) instead of guesses. Select the language database with the optional `language` argument (dotnet, python, rust, angular, or typescript; common spellings such as C#, .NET, py, ts, rs are accepted); when `language` is omitted the server uses a language token from the keywords, and defaults to dotnet when neither is present. The remaining keywords are the query, e.g. keywords ["HybridCache","stampede"] with language "dotnet", or keywords ["asyncio","await"] with language "python".',
	parameters: pi.zod.object({
		keywords: pi.zod.array(pi.zod.string()),
		// Optional knowledge base selector. The agent normally sends one; when it is
		// absent the application reads a language token from the keywords.
		language: pi.zod.string().optional(),
	}),

	async execute(toolCallId, params, onUpdate, _ctx, signal) {
		const keywords = params.keywords ?? [];
		const language = typeof params.language === 'string' && params.language.trim() !== ''
			? params.language.trim()
			: undefined;
		// The app resolves the knowledge base from this payload exactly as the MCP tool does:
		// `language` wins when it is a supported value, otherwise the keywords are scanned.
		const payload = language ? { keywords, language } : { keywords };
		const args = ['-b', DATA_DIR, '--json', JSON.stringify(payload)];

		const result = await pi.exec(EXECUTABLE, args, { signal, cwd: pi.cwd });
		if (result.killed) {
			throw new Error('fewshot-patterns execution was cancelled');
		}
		if (result.code !== 0) {
			throw new Error(
				`${EXECUTABLE} exited with code ${result.code}: ${String(result.stderr ?? '').trim()}`
			);
		}

		const text = String(result.stdout ?? '');
		onUpdate?.({ content: [{ type: 'text', text }] });
		return {
			content: [{ type: 'text', text }],
			details: { keywords, language, exitCode: result.code },
		};
	},
});

export default factory;
