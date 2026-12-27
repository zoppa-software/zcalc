# zcalc

[日本語](README.md)

zcalc is a .NET 10 console calculator with English and Japanese interfaces. It supports arithmetic, integer bitwise operations, and date and time calculations.

## Getting started

Install the .NET 10 SDK and Git, then run these commands from the repository root. The first command fetches ZoppaBnfLibrary for command-line argument parsing.

```sh
git submodule update --init
dotnet restore src/ZCalc.csproj
dotnet build src/ZCalc.csproj --no-restore
dotnet run --project src/ZCalc.csproj --no-build -- --lang en
```

Use `--lang ja` for Japanese. If you omit `--lang`, zcalc uses the environment's UI language and falls back to English when a translation is unavailable.

### Evaluate expressions from the command line

```sh
zcalc --formula "2*(3+4)" --lang en --formula "0xFF & 0b1010"
```

This prints `14` and `10` on separate lines, then exits without reading standard input or saving history. Pass each expression as a single argument. The last `--lang` applies to all expressions.

Calculation errors go to standard error. Processing continues with the next expression. The exit code is `0` on success or `1` if any calculation failed. Invalid arguments cause exit code `2` before any calculation runs.

## Tests

Run the xUnit tests for expression parsing, number formatting, and command-line arguments from the repository root.

```sh
dotnet test src/ZCalc.slnx -c Release
```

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

Use `0b`, `0o`, and `0x` for binary, octal, and hexadecimal input. Use `base 2`, `base 8`, `base 16`, or `base 10` to change the output base. Decimal output defaults to 50 significant digits. Use `precision N` to select 1 to 64 significant digits for the current session. For other bases, a trailing `…` means that more fractional digits exist.

The 30 most recent expressions are saved across sessions, including expressions submitted through standard input. The history file is stored at `%LOCALAPPDATA%/ZCalc/history.txt` on Windows and `${XDG_DATA_HOME:-$HOME/.local/share}/ZCalc/history.txt` on Linux.

You can also run expressions and commands one line at a time through standard input.

```sh
printf '%s\n' 'base 16' '0b1010 + 5' | dotnet run --project src/ZCalc.csproj --no-build -- --lang en
```

The example prints `0xF`. For internal precision and operator precedence, see the [design document in Japanese](Design_doc.md).

Numbers use 64 bytes of packed BCD and range from −5 × 10⁶³ inclusive to 5 × 10⁶³ exclusive. Inputs and arithmetic results are truncated toward zero at 64 decimal places. F2 inserts the stored value before display rounding.

## Scientific notation, powers, and shifts

| Expression | Result |
| --- | --- |
| `1.2e-12 * 5e8` | `0.0006` |
| `(0xAB << 8) \| 0xCD` | `43981` (`0xABCD` after `base 16`) |
| `-5 >> 1` | `-3` |
| `2 ** 3 ** 2` | `512` |
| `2 ** -3` | `0.125` |

Decimal input accepts `e` or `E` for scientific notation. Shifts require integer operands and a nonnegative count. Power accepts integer exponents from −1000 to 1000 and groups from right to left. Unary operators bind more tightly than power, so `-2 ** 2` gives `4`.

In interactive mode, press `Ctrl+R` and type to search history from newest to oldest, ignoring case. Press `Ctrl+R` again for older matches, `Enter` to recall an expression for editing, or `Esc` to restore the previous input.

## Generate random integers

`rand(min, max[, count[, repeat]])` draws integers from min through max, including both endpoints. The count must be an integer from 1 through 10000 and defaults to 1.

Set the fourth argument to `0` for distinct values. Use `1` or omit it to allow repeats. Requesting more distinct values than the range contains produces an error. When drawing multiple distinct integers, decimal output keeps all digits so rounding cannot make different values look identical.

| Input | Example output |
| --- | --- |
| `rand(1, 6)` | `4` |
| `rand(-2, 2, 4)` | `-1, 2, 0, -1` |
| `rand(1, 6, 6, 0)` | `4, 1, 6, 3, 5, 2` |
| `rand(1, 2, 3, 1)` | `2, 1, 2` |
| `rand(1, 6) + rand(1, 6)` | `7` |

You can use a single result in calculations. Multiple results appear on one line separated by commas. F2 inserts the last value. From the command line, run `zcalc --formula "rand(1, 6, 3)"`.

## Reusing the previous result

`ans` refers to the last successful result at full internal precision. It works in interactive mode, on standard input, and across multiple `--formula` arguments in one invocation. A failed calculation preserves the last result. When a calculation generates multiple random integers, `ans` uses the last one.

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
