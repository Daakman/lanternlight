# Software Bill of Materials

Lanternfall is a proprietary project. This file lists third-party packages
used to build, test, or restore the repository.

| Package | Version | License | Vendored | Redistribution |
|---|---|---|---|---|
| Godot.NET.Sdk | 4.8.0 | MIT | Yes, `godot/local-feed/` | Allowed under MIT with notice |
| GodotSharp | 4.8.0 | MIT | Yes, `godot/local-feed/` | Allowed under MIT with notice |
| GodotSharpEditor | 4.8.0 | MIT | Yes, `godot/local-feed/` | Allowed under MIT with notice |
| Godot Source Generators | 4.8.0 | MIT | Yes, `godot/local-feed/` | Allowed under MIT with notice |
| .NET SDK / runtime | 10.0.x | MIT | No | Follow Microsoft/.NET terms |
| Python | 3.13 | PSF | No | Follow PSF terms |
| pytest | 8.3.4 | MIT | No | Allowed under MIT with notice |
| pytest-cov | 6.0.0 | MIT | No | Allowed under MIT with notice |
| ruff | 0.8.6 | MIT | No | Allowed under MIT with notice |

Godot packages are restored from `godot/local-feed/` through `godot/nuget.config`.
See `THIRD_PARTY_NOTICES.md` for the MIT license text.
