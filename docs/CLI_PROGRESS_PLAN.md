# CLI progress presentation

- [x] Keep the spinner, fixed-width bar, percentage and elapsed time before the changing file name.
- [x] Show completed/total files for archive operations and current/total parts plus bytes for split/join.
- [x] Label archive percentages as file-based; do not imply an inaccurate byte-based ETA.
- [x] Show preparation separately and keep the progress active until the operation finishes.
- [x] Preserve redirected output and machine-readable JSON; escape file names as plain text.
- [x] Verify long and short names, narrow terminals, redirected output, and affected commands.
- [ ] Verify interactive rendering in Windows Terminal and cancellation during every command.
