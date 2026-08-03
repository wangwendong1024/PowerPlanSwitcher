# PowerPlanSwitcher Third-Party Notices

This file records the SQLite components distributed with the Windows x64
PowerPlanSwitcher package. Upstream license terms remain authoritative.

## Microsoft.Data.Sqlite.Core 6.0.36

- Component: lightweight ADO.NET provider used by the incident recorder
- Version: `6.0.36`
- Copyright: .NET Foundation and contributors
- License: MIT
- Source: <https://github.com/dotnet/efcore>
- Package: <https://www.nuget.org/packages/Microsoft.Data.Sqlite.Core/6.0.36>
- License text: <https://github.com/dotnet/efcore/blob/v6.0.36/LICENSE.txt>

## SQLitePCLRaw.bundle_e_sqlite3 2.1.12

- Component: SQLitePCLRaw provider/bundle and native-library integration
- Version: `2.1.12`
- Copyright: SourceGear, LLC and contributors
- License: Apache License 2.0
- Source: <https://github.com/ericsink/SQLitePCL.raw>
- Package: <https://www.nuget.org/packages/SQLitePCLRaw.bundle_e_sqlite3/2.1.12>
- License text: <https://www.apache.org/licenses/LICENSE-2.0>

The bundle resolves the matching SQLitePCLRaw provider and
`SQLitePCLRaw.lib.e_sqlite3 2.1.12` native assets. PowerPlanSwitcher uses the
`win-x64` `e_sqlite3.dll` asset installed beside its executables.

## SQLite 3.53.3

- Component: SQLite database engine contained in `e_sqlite3.dll`
- Version: `3.53.3`
- Copyright status: public domain
- Project: <https://www.sqlite.org/>
- Public-domain dedication: <https://www.sqlite.org/copyright.html>

SQLite's project page states that the SQLite source code is in the public
domain. The separately licensed SQLitePCLRaw integration remains subject to the
Apache License 2.0 notice above.
