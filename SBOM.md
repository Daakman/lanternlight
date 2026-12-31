# Software Bill of Materials

Vesper Inquest is a proprietary project. This file lists third-party packages
used to build, test, or restore the repository.

| Package | Version | License | Vendored | Redistribution |
|---|---|---|---|---|
| Godot.NET.Sdk | 4.8.0 | MIT | Yes, `godot/local-feed/` | Allowed under MIT with notice |
| GodotSharp | 4.8.0 | MIT | Yes, `godot/local-feed/` | Allowed under MIT with notice |
| GodotSharpEditor | 4.8.0 | MIT | Yes, `godot/local-feed/` | Allowed under MIT with notice |
| Godot Source Generators | 4.8.0 | MIT | Yes, `godot/local-feed/` | Allowed under MIT with notice |
| .NET SDK / runtime | 10.0.x | MIT | No | Follow Microsoft/.NET terms |

Godot packages are restored from `godot/local-feed/` through `godot/nuget.config`.
See `THIRD_PARTY_NOTICES.md` for the MIT license text.
