# SQLite, Microsoft.Data.Sqlite, SQLitePCLRaw

Used for the thumbnail cache of the gallery and the filmstrip (`thumbnails.db` in `%LocalAppData%\VIDEOit`).

| Component | Version | License | Shipped as |
| --- | --- | --- | --- |
| [SQLite](https://sqlite.org/) | 3.x (inside `e_sqlite3.dll`) | Public domain ([sqlite.org/copyright.html](https://sqlite.org/copyright.html)) | native library `e_sqlite3.dll` |
| [Microsoft.Data.Sqlite.Core](https://github.com/dotnet/efcore) | 10.0.15 | MIT – [LICENSE-MIT.md](LICENSE-MIT.md) | `Microsoft.Data.Sqlite.dll` |
| [SQLitePCLRaw](https://github.com/ericsink/SQLitePCL.raw) (core, provider.e_sqlite3, lib.e_sqlite3) | 2.1.13 | Apache-2.0 – [LICENSE-APACHE-2.0.md](LICENSE-APACHE-2.0.md) | `SQLitePCLRaw.*.dll`, `e_sqlite3.dll` |

Copyright © .NET Foundation and Contributors (Microsoft.Data.Sqlite); Copyright © Eric Sink (SQLitePCLRaw).
SQLite: the authors disclaim copyright to the source code; "May you do good and not evil."
