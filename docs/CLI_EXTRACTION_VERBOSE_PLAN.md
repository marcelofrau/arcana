# CLI extraction verbosity

- [x] `extract --verbose` (`-v`) displays a rolling window of the last ten successfully extracted or overwritten paths.
- [x] `extract --verbose-all` prints every successfully extracted or overwritten path to terminal scrollback.
- [x] Both modes keep the live progress line below the file listing. The flags are mutually exclusive.
- [x] Skipped and incomplete files are not reported as extracted.
- [x] Do not write per-file events to Serilog. The compact mode has no per-file callback.
- [x] With redirected output, the recent mode prints the final ten paths; the all mode prints all paths.
- [x] Keep the recent queue bounded and serialize console writes from parallel extraction workers.
- [x] Verify nested names, parallel extraction, skipped files, redirected output, and a 27,877-file archive.
- [x] Verify both modes in an 80-column WSL terminal.
- [ ] Verify interactive rendering on Windows Terminal and cancellation during verbose extraction.
