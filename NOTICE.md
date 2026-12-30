# MS43 Emulator

Copyright (c) 2026 raph559 and contributors.

The [MS43 Source Available License 1.0](LICENSE) covers the project's own emulator, command-line
tool, tests, scripts, drive scenarios and documentation. It permits professional use and free
redistribution subject to its terms. Contact [raph559](https://github.com/raph559) for written
permission to sell copies, distribute paid bundles or charge for access.

Earlier grants remain valid. The code released under GPL-3.0-only up to and including
[v0.6.5-rc.1](https://github.com/raph559/MS43_EMULATOR/tree/v0.6.5-rc.1) remains available under
[that license](LICENSES/GPL-3.0-only.txt). Those grants do not extend to later changes offered
only under the new license.

## Separate works

- The test files `tests/Ms43Sim.Tests/fixtures/overlay.hex` and
  `tests/Ms43Sim.Tests/fixtures/live_overlay_v10.hex` are builds of the
  [firmware overlay](https://github.com/raph559/MS43X001_CUSTOM). They retain their
  [GPL-3.0-only terms](LICENSES/GPL-3.0-only.txt). The emulator release archives omit these files.
- The emulator ships without ECU images. MS43X001 is by the
  [MS4X project](https://github.com/ms4x-net/MS43X-Custom-Firmware). Siemens software,
  user-supplied firmware and calibrations remain subject to their own terms.
- The C166 instruction set manual and C167CR user's manual belong to Infineon and are
  distributed separately by their publisher.
- The self-contained releases include the [.NET runtime](https://github.com/dotnet/runtime)
  under its own license. Test dependencies retain their own licenses.
