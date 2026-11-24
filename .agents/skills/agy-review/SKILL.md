---
name: agy-review
description: Get a second opinion or code review from Google's Antigravity CLI (`agy`) or an independent fresh-context Antigravity reviewer. Use this skill whenever the user says "ask Antigravity", "agy review", "review with agy", "get Antigravity's opinion", or wants an Antigravity-specific review. Also invoke proactively after completing any non-trivial code change — before declaring the task done — to get an independent perspective from a model trained differently.
metadata:
  mcpmarket-version: 1.0.0
---
# Antigravity (`agy`) Review

Use the Antigravity CLI (`agy`)—or an independent fresh-context Antigravity review subagent when `review.js` / `agy` CLI is not installed on the host—to get an adversarial second opinion on functionality, architecture, edge cases, security, and UI/UX design.

## Locating `review.js`

Check if `second-opinion-skill`'s `review.js` runner and `agy` CLI are available:

```bash
REVIEW_SCRIPT=$(printf '%s\n' ~/.claude/plugins/cache/second-opinion-skill/second-opinion-skill/*/bin/review.js 2>/dev/null | sort -V | tail -1)
```

- When `$REVIEW_SCRIPT` and `agy` are installed, execute all reviews through `review.js` (do not invoke `agy` directly):

  | What to review | Flag |
  |---|---|
  | Unstaged changes | `--diff=unstaged` |
  | Staged changes | `--diff=staged` |
  | Last commit | `--diff=last-commit` |
  | Branch vs main | `--diff=branch` |
  | Custom range | `--diff="HEAD~3..HEAD"` |
  | Specific file | `--file=<absolute-path>` |
  | General question | *(no flag)* |

  ```bash
  "$REVIEW_SCRIPT" --engine=agy --cwd=<repo-path> [--diff=<spec>|--file=<path>] "<review template>"
  ```

- When running from an agent harness where `review.js` writes to a temp file (`LOG FILE: <path>`), read that file path in full with your file-reading tool instead of piping stdout. Pass `--log=<path>` for a known path or `--log=-` for stdout tee.

## Native Antigravity Fallback (When `review.js` / `agy` CLI Is Absent)

If `$REVIEW_SCRIPT` or `agy` is missing on the machine (e.g., running directly inside Antigravity IDE / Antigravity 2.0):

1. Invoke a fresh-context, read-only `research` subagent (`TypeName: "research"`, `Role: "Antigravity Adversarial Reviewer"`) that has **not** seen the author's design rationale or prior turns.
2. Direct it to inspect the repository source files directly and evaluate:
   - Overall Verdict: `SHIP`, `REVISE`, or `RETHINK`
   - Functional correctness, edge cases, race conditions, and error handling
   - Security, auth boundaries, and data integrity
   - UI/UX ergonomics, layout responsiveness, and accessibility
   - Prioritized findings (`P0`, `P1`, `P2`) with exact file paths and line references.

## Presenting Results

Show Antigravity's full response under a `## Antigravity's Take` heading. Don't filter or summarize — let the raw review speak. If Antigravity raises issues that need fixing, address them and note what changed.
