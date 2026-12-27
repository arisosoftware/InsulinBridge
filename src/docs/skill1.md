---
name: legacy-sqlite-ado-net
description: Enforce legacy SQLite (< 3.24) SQL syntax compatibility and Microsoft.Data.Sqlite.Core 6.x patterns when generating C# database code.
---

# Legacy SQLite & Microsoft.Data.Sqlite.Core 6.x Guidelines

## Environment Context
- **Packages**: `Microsoft.Data.Sqlite.Core` v6.0.36 + `SQLitePCLRaw.provider.sqlite3` v2.1.10 (dynamically links to host OS native `libsqlite3`, which may be older than SQLite 3.24).
- **Initialization**: Ensure `SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());` is respected; never inject `SQLitePCL.Batteries.Init()` or `e_sqlite3` bundle references.

## Forbidden Modern SQLite Features (Strict)
Do **NOT** use any SQLite syntax introduced in SQLite 3.24.0 or later:
1. **NO `ON CONFLICT (...) DO UPDATE` / `DO NOTHING` (UPSERT)** (added in 3.24.0).
2. **NO Window Functions** (`ROW_NUMBER()`, `RANK()`, `OVER (...)`, added in 3.25.0).
3. **NO `RETURNING` clause** on `INSERT`, `UPDATE`, or `DELETE` (added in 3.35.0).
4. **NO `DROP COLUMN` or `RENAME COLUMN`** in `ALTER TABLE` (added in 3.35.0 / 3.25.0).
5. **NO `UPDATE ... FROM` joins** (added in 3.33.0).
6. **NO `JSON` operators** (`->`, `->>`, added in 3.38.0).

## Required SQL Patterns
1. **Upsert Pattern**: Always perform an `UPDATE ... WHERE <key>` first within the active `SqliteTransaction`, check `ExecuteNonQueryAsync() == 0`, and then execute `INSERT INTO <table> (<explicit_columns>) VALUES (...)`. (Use `INSERT OR REPLACE` only when full-row replacement has no foreign-key side effects).
2. **Last Inserted ID**: Use `SELECT last_insert_rowid();` instead of `RETURNING Id`.
3. **Explicit Columns**: Always specify explicit column names in `INSERT INTO` statements rather than positional `VALUES (...)`.
4. **Parameter Binding**: Use `$param` prefix with `cmd.Parameters.AddWithValue(...)` and pass `CancellationToken` to all async ADO.NET calls (`ExecuteReaderAsync`, `ExecuteNonQueryAsync`, `ReadAsync`).
