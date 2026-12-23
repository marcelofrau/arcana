# Arcana CLI Reference

> This reference contains outdated option descriptions. Use `arcana-cli --help`
> and `arcana-cli <command> --help` for the current interface. Examples below use
> the older `arcana` CLI name; replace it with `arcana-cli` in release ZIPs.

## Global Usage

```shell
arcana [command] [options] [arguments]
arcana --version   # implicit via System.CommandLine v2
arcana --help
```

### Global Options

| Option | Description |
|---|---|
| `--no-color` | Disable ANSI colors (Spectre.Console) — also detected pre-parse |
| `--log-level <level>` | Serilog level (trace/debug/info/warning/error/fatal). |

### Exit Codes

| Code | Meaning |
|---|---|
| 0 | Success |
| 1 | Error (exception in command, or validation failure) |

There is no richer exit-code scheme yet. Several commands re-throw inside `Output.Status(...)`, which surfaces as an unhandled exception.

## Commands

### `arcana compress`

Compress files/directories into a **ZIP** archive.

```shell
arcana compress <source>... -o <output> [options]
```

| Option | Alias | Default | Notes |
|---|---|---|---|
| `-o, --output` | | (required) | Output path |
| `-f, --format` | | `zip` | ⚠️ Accepted but **ignored** — output is always ZIP |
| `-l, --level` | | `5` | Clamped 0–9 |
| `-p, --password` | | | Encryption password |

```shell
arcana compress release/ -o release.zip -l 9
```

### `arcana extract`

Extract any supported archive.

```shell
arcana extract <archive> [output-directory] [options]
```

| Argument | Description |
|---|---|
| `archive` | Path to archive (any supported format) |
| `output-directory` | Extraction target (default `.`) |

| Option | Alias | Default | Notes |
|---|---|---|---|
| `-p, --password` | | | Archive password |
| `--overwrite` | | `false` | Replace existing files |
| `-v, --verbose` | | `false` | Show the last 10 extracted files above progress |
| `--verbose-all` | | `false` | Print every extracted file above progress |

```shell
arcana extract backup.7z
arcana extract archive.zip ./out
arcana-cli extract archive.zip ./out --verbose
arcana-cli extract archive.zip ./out --verbose-all
```

The verbose flags are mutually exclusive. Skipped files are not listed as extracted.
When redirected, `--verbose` prints the last 10 completed paths and `--verbose-all`
prints every completed path.

### `arcana list`

List archive contents as a table.

```shell
arcana list <archive> [options]
```

| Option | Alias | Description |
|---|---|---|
| `-l, --detailed` | | Detailed listing (size, ratio, date, method) |

```shell
arcana list archive.zip -l
```

### `arcana convert`

Convert between archive formats (ZIP / 7z / Zstandard).

```shell
arcana convert <source> -o <output> [options]
```

| Option | Alias | Default | Description |
|---|---|---|---|
| `-o, --output` | | (required) | Output path |
| `-f, --format` | | auto | Output format (zip / 7z / zstd) |
| `-l, --level` | | `5` | Clamped 0–10 |

```shell
arcana convert backup.7z -f zip -o backup.zip
```

### `arcana hash`

Compute file checksums.

```shell
arcana hash <file>... [options]
```

| Option | Alias | Default | Description |
|---|---|---|---|
| `-a, --algorithm` | | `SHA256` | MD5, SHA1, SHA256, SHA512 (case-insensitive) |
| `--verify <hash or file>` | | | Expected hash (one input file), or a file with checksums to verify against |

Exits with code 1 when a hash does not match, a file is missing, or no checksum was found.

```shell
arcana hash setup.exe -a sha256
arcana hash setup.exe -a sha256 --verify setup.exe.sha256
```

### `arcana split`

Split a file into parts.

```shell
arcana split <file> [options]
```

| Option | Alias | Default | Description |
|---|---|---|---|
| `-s, --part-size` | | `100M` | Size with `K`/`M`/`G` suffix (e.g. `10M`, `100M`, `1G`) |
| `-o, --output` | | `.` | Output directory |
| `--hjsplit` | | `false` | HJSplit-compatible naming (`.001`, `.002`, …) |

```shell
arcana split movie.iso -s 100M --hjsplit -o parts/
```

### `arcana join`

Join split parts back.

```shell
arcana join <parts>... [options]
```

| Option | Alias | Default | Description |
|---|---|---|---|
| `-o, --output` | | `output` | Output file path. An existing directory restores the original file name there, without overwriting |

Parts are auto-discovered when one part is given (`AutoDiscoverParts`).

```shell
arcana join "parts/movie.iso.001" -o movie.iso
```

### `arcana benchmark`

Run compression benchmarks (ZIP, 7z, Zstd).

```shell
arcana benchmark [options]
```

| Option | Alias | Default | Description |
|---|---|---|---|
| `-d, --data` | | `tiny` | Payload size: `tiny`, `1k`, `small`, `1m`, `medium`, `10m` |

Data is generated with a fixed random seed (`Random(42)`), so runs are reproducible.

```shell
arcana benchmark -d 10m
```

## Unimplemented Options (roadmap)

Options listed in earlier documentation that do **not** exist in the current CLI: `--quiet`, `--solid`, `--solid-block`, `--volume-size`, `--exclude`, `--store-json`, `--password-file`, `--filter`, `--flat`, `--strip-components`, `--test`, `--list`, `--tree`, `--delete-after`, `--source-password`, `--delete-source`, `--format bsd/sun`, stdin/stdout piping.

## Notes

- **`--format` on `compress`** is accepted but ignored (always ZIP). Use `convert` for other output formats.
- **`extract --password` / `--overwrite`** apply to archive opening and extraction.
- **Logging** defaults to `Warning` and can be changed with `--log-level`.
