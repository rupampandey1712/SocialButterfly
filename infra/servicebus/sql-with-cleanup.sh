#!/bin/bash
# SQL Server for the local Service Bus emulator, with a watchdog for orphaned emulator files.
#
# The emulator recreates its databases (SbGatewayDatabase, SbMessageContainerDatabase*) every
# time it starts. If SQL Server kept the old .mdf/.ldf files without the databases being
# registered (seen after Docker Desktop restarts / reboots), CREATE DATABASE fails with error
# 5170 "file already exists" and the emulator crash-loops forever.
#
# The watchdog deletes only files that (1) belong to the emulator (Sb* names), (2) are not
# registered in sys.master_files, i.e. SQL Server is not using them, and (3) were last modified
# over 2 minutes ago, so files of a database being created right now are never touched.
# The emulator's restart policy then retries and succeeds. Local development only.

set -u
sql_pid=$$
sqlcmd=/opt/mssql-tools18/bin/sqlcmd
data_dir=/var/opt/mssql/data

(
  while kill -0 "$sql_pid" 2>/dev/null; do
    sleep 20
    registered=$("$sqlcmd" -C -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -h -1 -W \
      -Q "SET NOCOUNT ON; SELECT physical_name FROM sys.master_files" 2>/dev/null) || continue
    [ -n "$registered" ] || continue # Never act on an empty answer.
    find "$data_dir" -maxdepth 1 -type f -name 'Sb*' \( -name '*.mdf' -o -name '*.ldf' -o -name '*.ndf' \) -mmin +2 -print |
      while IFS= read -r file; do
        if ! grep -qixF "$file" <<<"$registered"; then
          echo "servicebus-sql: removing orphaned Service Bus emulator file $file"
          rm -f -- "$file"
        fi
      done
  done
) &

# Same process (PID) as before, so signals and shutdown behave exactly like the stock image.
exec /opt/mssql/bin/sqlservr
