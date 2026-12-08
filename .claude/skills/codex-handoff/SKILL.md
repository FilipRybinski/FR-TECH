---
name: codex-handoff
description: Hand the current work over to Codex (or a fresh session) without losing the thread - write .claude/notes/HANDOFF-CODEX.md with the request, what is done, what is next, traps and verification state, then open a Codex session on it. Use when the context window is close to full (about 95 %, the conversation was already compacted once, or the system warns about context), when the user says "przekaż do codexa", "podsumowanie dla codexa", "otwórz codexa", or before stopping a long multi-part task unfinished.
---

# Handoff to Codex

The user wants long tasks to survive the end of a session: once the context is nearly used up (about 95 %), stop
starting new work, write the handoff, and open Codex on it. Claude cannot read an exact percentage, so treat any of
these as "95 %": the conversation was compacted before, a system note says context is low, or the task still has many
steps after a long session. When unsure, write the handoff early and keep it updated; it costs little.

## 1. Write `.claude/notes/HANDOFF-CODEX.md`

Local notes folder (excluded from git). Polish, short, concrete; paths and names, not prose. Overwrite the previous
handoff, or update it when it is for the same task. Sections, in this order:

1. **Czytaj najpierw**: `.claude/CLAUDE.md`, `CLAUDE.local.md`, `.claude/notes/PODSUMOWANIE.md`, the spec / mockups of the task.
2. **Prośba użytkownika**: what was asked, in the user's own terms, plus every rule they gave in the session
   (commit only on request, no Co-Authored-By, reminders, language of texts...).
3. **Zrobione**: per area (backend, frontend, docs), with file paths, new names (endpoints, types, methods) and how it
   was verified (tests and counts, live checks). Mark what is written but not verified.
4. **Następny krok (tu przerwano)**: the exact place work stopped, then the rest in order, each item specific enough to
   start without reading this conversation (files, texts from mockups, error codes, decisions taken).
5. **Pułapki**: things learned the hard way (tool quirks, module boundaries, fakes, migrations).
6. **Stan weryfikacji**: which checks have not run since the last change (`npm run check`, `dotnet test MyApp.sln`,
   `local-stack`), and that nothing is committed unless it is.

Also make sure the shared records a fresh agent reads are current: `.claude/handoff/HANDOFF.md` (contract entries),
PODSUMOWANIE "Do zrobienia". Do not duplicate them in the handoff: point to them.

## 2. Open Codex

Codex CLI is installed (`codex` in `C:\Program Files
odejs`). Open it in a new terminal window in the repo, with the
handoff as the first prompt. **Never in read-only mode**: started without flags it may come up read-only and cannot write
a single file (user feedback 2026-12-08). Always pass `--sandbox workspace-write` (edits inside the repo) and
`--ask-for-approval on-request` (it asks before anything outside). PowerShell:

```powershell
$codex = Start-Process -PassThru -FilePath "cmd.exe" -WorkingDirectory "Y:\MyApp" -ArgumentList '/k', 'codex --sandbox workspace-write --ask-for-approval on-request --cd Y:\MyApp "Przeczytaj .claude/notes/HANDOFF-CODEX.md i kontynuuj prace od sekcji Nastepny krok. Zasady projektu: .claude/CLAUDE.md i frontend/.claude/CLAUDE.md."'
```

Keep the prompt in ASCII (no Polish letters): cmd.exe passes them garbled. Remember the PID of the `cmd.exe` that
`Start-Process -PassThru` returns: to close that session later, `taskkill /T /F /PID <pid>` ends only that window and
its children, never the Codex desktop app or the user's other Codex sessions.

Opening a window is visible to the user: do it when they asked for Codex (now or earlier in the session, e.g. "przy 95 %
przekaż do codexa"). Otherwise write the handoff and give them the command.

## 3. Tell the user

Two or three lines: where the handoff is (full path), that Codex was opened (or the command), and what Codex starts
with. Then stop working on the task in this session, so the two agents do not edit the same files.
