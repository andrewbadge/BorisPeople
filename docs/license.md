# License

[← Back to the README](../README.md)

Copyright (C) 2026 Andrew Badge.

This program is free software: you can redistribute it and/or modify it under the terms of the
**GNU General Public License** as published by the Free Software Foundation, either version 3 of
the License, or (at your option) any later version. It is distributed in the hope that it will be
useful, but **without any warranty**; without even the implied warranty of merchantability or
fitness for a particular purpose. See [`LICENSE`](../LICENSE) for the full text, which the installer
also places beside the executable as `LICENSE.txt`.

### Third-party components

The MSI bundles components that are not covered by this project's license:

| Component | License | Where |
|---|---|---|
| .NET runtime | MIT | Self-contained in the app |
| Windows App SDK (WinUI 3) | MIT, with Microsoft's redistributable runtime terms | Self-contained in the app |
| Microsoft Authentication Library (`Microsoft.Identity.Client`, `.Broker`) | MIT | Signs in through the Windows account broker |
| NLog | BSD 3-Clause | Writes the log file |

The Windows SDK build tools and the WiX Toolset are used only to build the app and the MSI; neither
ships.

## Trademarks

Microsoft, Microsoft 365, Entra ID, Microsoft Graph, Teams and Windows are trademarks of the
Microsoft group of companies. They are used here only to say what this project works with. This
project is not affiliated with, endorsed by or sponsored by Microsoft.
