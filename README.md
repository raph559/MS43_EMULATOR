<div align="center">

# MS43 Emulator

**Run a Siemens MS43 bin from power-on on your PC, drive it, and see what the ECU does, before you flash it.**

A cycle-counted emulator of the MS43's Infineon C167CR and its board, with an engine and a car around it.<br>
It runs the real firmware, unmodified: stock MS430069-family software, MS43X001, or your own patched bin.

[![MS43 Source Available License](https://img.shields.io/badge/license-MS43%20Source%20Available-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4.svg)](https://dotnet.microsoft.com/)
[![Support on Ko-fi](https://img.shields.io/badge/Support%20on%20Ko--fi-343B45?logo=kofi&logoColor=FF5E5B)](https://ko-fi.com/raph559)

[What it does](#what-it-does) · [Quick start](#quick-start) · [Drives and checks](#drives-and-checks) · [Compare two bins](#compare-two-bins) · [Build and test](#build-and-test) · [Reference](docs/reference.md) · [Buy me a coffee](#buy-me-a-coffee)

</div>

> [!IMPORTANT]
> A pass from the emulator means the firmware did what its own logic says, on the inputs a drive feeds it. It is
> **not** an engine-safety clearance: there is no combustion, knock or octane model, no measured fuelling and no
> thermal model. Every report says so (`physical calibration safety: NotEvaluated`). Judge a calibration on the
> car, with the right instruments.

## What it does

<p align="center">
  <img src="docs/assets/how-it-works.svg" width="100%" alt="How it works: your bin, as MS4X Flasher would write it, runs on the emulated ECU (C167CR CPU, peripherals, board) with an engine and car around it, driven by a drive file and a K-line tester; 16 checks give a verdict and a report">
</p>

- **Boots the real firmware.** The boot block, the checksum tasks, the monitoring-module handshake and the
  scheduler run as on the ECU. A key-off runs the after-run, writes the EEPROM and drops the main relay; the
  next key-on reads it back.
- **Runs an engine and a car around it.** A warm engine idles on the firmware's own target. Every spark, dwell
  and injection is the firmware's decision, logged with the crank angle and the values behind it.
- **Plays drives.** A short text file says what the driver does: key on, crank, idle, pull in 4th, lift, clutch
  in, A/C on, a fault. Drives run across power cycles, from a blank or a seasoned EEPROM.
- **Checks the run.** 16 checks look at crashes, resets, the scheduler, the outputs and the engine, and every
  fault code is explained or flagged. The verdict is pass, fail or incomplete.
- **Talks on the K-line.** A tester on ASC0 plays the DS2 session of
  [MS43 Tuner](https://github.com/raph559/MS43_TUNER), so logging and live tuning are tested against the real
  firmware.
- **Compares two bins.** Both bins go through the same drives, and the report lists their calibration, code and
  behaviour differences, down to the cylinder and the crank degree.

It was built to develop [MS43 Tuner](https://github.com/raph559/MS43_TUNER) and the live-tuning overlay
([MS43X001_CUSTOM](https://github.com/raph559/MS43X001_CUSTOM)): every overlay version ran here, on scripted
drives, before it went near a car.

### Overlay and flash tests

The emulator identifies MS43X001 V10.5, V11, firmware `0.4`, firmware `0.5` (`H4SW` three-slot map switch), firmware `0.6` (198-entry catalogue with 28-byte bitmap and 15 additional live-tunable tables), firmware `0.6.1` (202 entries with the four full-load VANOS curves), firmware `0.6.5` (203 entries with per-slot fixed boost PWM) and firmware `0.7` (every setting per slot, the slot kept after key-off). Firmware `0.5` and later come as single-slot and `H4SW` builds. Set `MS43_X001_BIN`, `MS43_FW07_BIN`, `MS43_FW065_BIN`, `MS43_FW061_BIN` and `MS43_FW06_BIN` (or `MS43_FW04_BIN` / `MS43_V11_BIN`) to exercise the C167 readers, VE selectors, blends, multi-tier zone priority, 8 simultaneous VEs, full-load zoned drives and second-CAN fence checks (`OverlayFw06Tests`, `OverlayFw04Tests` and `OverlayV11Tests`). The optional `MachineOptions.ModelFlashChip` model lets tests exercise interrupted writes and restart behaviour. The default machine configuration is unchanged.

With `MS43_FW065_BIN` or `MS43_FW07_BIN` set to an unmodified build, `AutoBlip065Tests` checks the stock
ASC1 decoder, the minimum speed and target under braking, missing and invalid samples, and
wired-only cars. The fourth-to-third drive compares the target with the two speed inputs as
the car slows from 90 to 60 km/h. The drive prescribes shaft speed, so it checks the target
calculation only. Actual rev matching needs vehicle feedback.

`OverlayFw07Tests` covers what firmware 0.7 adds. Set `MS43_FW07_BIN` to the steering-wheel
build, `MS43_FW07_PEDAL_BIN` to the pedal build and `MS43_FW07_SINGLE_BIN` to the single-slot
build; each test runs on the builds that are given. It checks the limits, cut type, pedal
tables, fuel and settings of each slot, the slot change from the app and every reason to refuse
it, launch control on the brake with both gearboxes and its rpm from the wheel, and a calibration
that lacks the slots. Two whole drives, one with a key cycle and one with a reset, have to start
again in the slot last used. With `MS43_X001_BIN` set, the pedal tables and the launch features are
also compared with the original program.

## What you need

| For | You need |
|:---|:---|
| **Building** | The [.NET 10 SDK](https://dotnet.microsoft.com/). Developed on Windows; it has no Windows-only code that we know of, but other systems are untested |
| **Running** | An MS43 bin (512 KiB). No bin and no firmware is included: bring your own |
| **Compare names** | Optionally, the MS43X001 XDF from the [MS4X project](https://github.com/ms4x-net/MS43X-Custom-Firmware), to name constants |

It has been developed and checked mostly on MS43X001 (M54B25) and the car file it runs on. The checks that read
the firmware's RAM know MS43X001's layout; on stock software those checks report *incomplete* rather than guess.

## Quick start

The [Releases](https://github.com/raph559/MS43_EMULATOR/releases) page has `ms43sim` ready to run for Windows and
Linux (x64, no .NET needed), with the standard drives next to it: unzip, then run `ms43sim boot my.bin` in that folder.
To build it yourself:

```bash
git clone https://github.com/raph559/MS43_EMULATOR.git
cd MS43_EMULATOR
dotnet build -c Release Ms43Sim.sln
```

Then, with your bin at `my.bin`:

```bash
# Boot it: does it reach the scheduler?
dotnet src/Ms43Sim.Cli/bin/Release/net10.0/ms43sim.dll boot my.bin

# Start the engine and idle for a minute
dotnet src/Ms43Sim.Cli/bin/Release/net10.0/ms43sim.dll run my.bin --engine warm-idle

# Run the seven standard drives, six at a time
dotnet src/Ms43Sim.Cli/bin/Release/net10.0/ms43sim.dll check my.bin --jobs 6
```

Each command writes a folder under `runs/`: a Markdown report, `events.csv` (every output change), `trace.csv`
(the firmware's variables every 100 ms), the EEPROM at the end and an `assessment.json`. The exit code is the
verdict: **0 pass, 1 fail, 4 incomplete**.

## Drives and checks

A drive is plain text, one step per line: how many seconds, then what happens.

```text
# The overrun fuel cut: a lift at 110 km/h in 4th, then the clutch in.
drive overrun
start seasoned
set coolant=90 oil=90 intake=33 ambient=20
3 on
1.5 crank rpm=200
6 idle
6 drive gear=4 speed=25..110 pedal=30
10 drive gear=4 speed=110..30 pedal=0    # the lift: the overrun fuel cut
2 drive gear=4 speed=30 pedal=0 clutch=1
5 idle
```

[`drives/`](drives) holds the seven standard drives (warm start, cold start, idle, part load, full load, overrun,
key cycle) and the overlay's own sets: the live-tuning session and its abuse, pops, the downshift blip and the map
watch. The drive file format, the options and the checks are in the [reference](docs/reference.md#drive-it-run---drive-and-check).

## Compare two bins

```bash
dotnet src/Ms43Sim.Cli/bin/Release/net10.0/ms43sim.dll compare stock.bin tuned.bin --jobs 6
```

`compare` runs both bins through the same drives and reports:

- **calibration:** every table, axis and constant with changed bytes;
- **code:** the changed byte ranges, with a listing;
- **behaviour:** where the two runs part, per cylinder for sparks and injections and per sample for the trace,
  with the operating point there (rpm, air mass, coolant, speed, the drive's line).

Tolerances are printed in every report. Read a code change on a drive in gear with care: any change in the
program's timing shifts the phase of the controllers, and the report says so.

## Build and test

```bash
dotnet build -c Release Ms43Sim.sln
dotnet test Ms43Sim.sln --filter "Category!=StandardDrives"
```

There are about a thousand xUnit tests: the instruction set against the manuals, every peripheral, board device
and engine plant, the K-line, drives, checks, the compare and the live-tuning overlay. The tests that boot or drive
real bins read them from a `bins/` folder you point to with `MS43_BINS_ROOT`, and check each one's SHA-256; those
bins are not published, so without them only the bin-free tests can run. The `StandardDrives` category (the long
drives) takes about ten minutes more.

To test V11 with your own input, set `MS43_X001_BIN` to the original supported 512 KiB file and
`MS43_V11_BIN` to the result of building the same input with
[MS43X001_CUSTOM](https://github.com/raph559/MS43X001_CUSTOM/tree/main/overlay) and `--version 11`.
Run `dotnet test tests/Ms43Sim.Tests -c Release --filter FullyQualifiedName~OverlayV11Tests`.
These tests skip when both paths are unset and use in-memory copies. They do not need a connected ECU.

On a desktop PC the emulator runs at around 110 to 130 million C167 cycles a second, about 5 times faster than
the real ECU; `check` of seven drives takes about half a minute with `--jobs 6`.

## Layout

| Path | Content |
|:---|:---|
| [`src/Ms43Sim.Core/`](src/Ms43Sim.Core) | The image tools, CPU, memory map, peripherals, board, engine and car, K-line, drives, checks, runners and the compare |
| [`src/Ms43Sim.Cli/`](src/Ms43Sim.Cli) | The `ms43sim` command: `boot`, `run`, `check`, `compare`, `decode` |
| [`tests/Ms43Sim.Tests/`](tests/Ms43Sim.Tests) | xUnit tests, and the overlay builds as Intel HEX fixtures |
| [`drives/`](drives) | The standard drives and the overlay's drives |
| [`tools/`](tools) | Python helpers for the C167 manuals and the decoder |
| [`HARDWARE.md`](HARDWARE.md) | Every device the emulator models, its evidence in the firmware and the manuals, and what is stubbed |
| [`docs/reference.md`](docs/reference.md) | The full manual: every command and option, the drive format, the compare's tolerances, and the assumptions of each development stage |

## Related projects

This project is one of three that work together:

- [MS43 Tuner](https://github.com/raph559/MS43_TUNER): the Windows app and command-line tool: live logging, map editing, live tuning, bin compare and road performance tests.
- [MS43X001 Custom](https://github.com/raph559/MS43X001_CUSTOM): MS43X001 with the live-tuning overlay that MS43 Tuner talks to, plus pops & bangs and a downshift blip.

## Contributing

Bug reports and pull requests are welcome; see [CONTRIBUTING.md](CONTRIBUTING.md). Never attach a bin to an issue
or a pull request: describe it (firmware, SHA-256) instead.

## Buy me a coffee

If MS43 Emulator helped you catch a bug on your PC before it reached your car,
you can [buy me a coffee on Ko-fi](https://ko-fi.com/raph559). ☕

I work on these tools in my spare time. Your support helps cover spare ECUs, cables and other test equipment.

## License

MS43 Emulator is free to use at home and in a workshop under the [MS43 Source Available License 1.0](LICENSE).
You can charge for testing, analysis and support. You need prior written permission to sell the software,
include it in a paid bundle or charge for access, including hosted access and subscriptions.

You can keep private changes or share a fork for free. When sharing changes, mark the fork as unofficial,
keep the credits and notices, and give recipients the matching source under the same license.

Earlier GPL grants remain valid, including [v0.6.5-rc.1](https://github.com/raph559/MS43_EMULATOR/blob/v0.6.5-rc.1/LICENSE).
The firmware overlay and its test files retain their GPL terms. See [NOTICE.md](NOTICE.md) for exclusions.
