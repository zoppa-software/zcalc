# zcalc

[日本語](README.md)

zcalc is a .NET 10 console calculator with English and Japanese interfaces. It supports arithmetic, integer bitwise operations, and date and time calculations.

## Getting started

Install the .NET 10 SDK and run these commands from the repository root. No external packages are required.

```sh
dotnet restore src/ZCalc.csproj
dotnet build src/ZCalc.csproj --no-restore
dotnet run --project src/ZCalc.csproj --no-build -- --lang en
```

Use `--lang ja` for Japanese. If you omit `--lang`, zcalc uses the environment's UI language and falls back to English when a translation is unavailable.

## Usage

Type an expression and press Enter. Use Left and Right to move the cursor, Backspace to delete the character before it, and Delete to remove the character at it. Use Up and Down to browse expression history. Pressing Down past the newest history entry restores the draft you were editing.

| Input | Result or action |
| --- | --- |
| `(2 + 3) * 4` | `20` |
| `sqrt(9 + log(10) * 7)` | `4` |
| `sin(0) + cos(0) + tan(0)` | `1`. Angles are in radians. |
| `0xFF & 0b1010` | `10` |
| `0x11 % 0o5` | `2` |
| `base 16` | Display subsequent numeric results in hexadecimal |
| `help` | Show help in the selected language |
| `exit` or `quit` | Exit |

Use `0b`, `0o`, and `0x` for binary, octal, and hexadecimal input. Use `base 2`, `base 8`, `base 16`, or `base 10` to change the output base. Decimal output is rounded to 28 significant digits. For other bases, a trailing `…` means that more fractional digits exist.

The 30 most recent expressions are saved across sessions, including expressions submitted through standard input. The history file is stored at `%LOCALAPPDATA%/ZCalc/history.txt` on Windows and `${XDG_DATA_HOME:-$HOME/.local/share}/ZCalc/history.txt` on Linux.

You can also run expressions and commands one line at a time through standard input.

```sh
printf '%s\n' 'base 16' '0b1010 + 5' | dotnet run --project src/ZCalc.csproj --no-build -- --lang en
```

The example prints `0xF`. For internal precision and operator precedence, see the [design document in Japanese](Design_doc.md).

## Reusing the previous result

In interactive mode, press F2 to insert the last successful result at the cursor. For example, evaluate `2+3`, then press F2 and type `*4` to evaluate `5*4`.

Numeric results are inserted in decimal at full internal precision, regardless of the output base. Date-time and duration results are enclosed in `#`. A calculation error leaves the previous successful result available. F2 has no effect until the first successful calculation in the session.

## Date and time calculations

Enclose a date (`YYYY-MM-DD`), date-time (`YYYY-MM-DD HH:mm[:ss]`), or duration (`[days.]HH:mm[:ss]`) in `#` or `##`. A date alone starts at midnight, and a time-only value is treated as a duration. A space or `T` can separate the date and time. Seconds support up to seven fractional digits.

Dates also accept slash-separated years, months, and days, as in `#2026/1/1#` or `#2026/01/01 09:30#`.

| Input | Result |
| --- | --- |
| `#2026-12-31 23:30# + #01:45#` | `2027-01-01 01:15:00` |
| `##2026-12-24## - ##2026-12-23##` | `1.00:00:00` |
| `#09:30# - #11:00#` | `-01:30:00` |

You can add or subtract a duration from a date or date-time, subtract two dates or date-times, and add or subtract durations. A duration of at least 24 hours in magnitude includes a day count followed by a period before the hours. Date and time output formats are independent of the `base` setting.

Use `weekday(#2026/1/1#)` to get the day of the week for a date or date-time. Monday is `1` and Sunday is `7`. This example returns `4` for Thursday.
