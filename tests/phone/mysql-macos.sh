#!/usr/bin/env bash
# Starts a throwaway MySQL 8.4 on a macOS runner (no Docker there), on 127.0.0.1:3306 with root's password "test", the same
# character set and collation as the Linux jobs. The data lives in the runner's temporary folder.
set -euo pipefail
# Homebrew now and then fails on a runner ("files could not be checked inside the macOS sandbox"): try three times.
for attempt in 1 2 3; do
  HOMEBREW_NO_AUTO_UPDATE=1 HOMEBREW_NO_INSTALL_CLEANUP=1 brew install --quiet mysql@8.4 > "$RUNNER_TEMP/brew.log" 2>&1 && break
  tail -n 5 "$RUNNER_TEMP/brew.log"
  [ "$attempt" = 3 ] && { echo "::error::could not install MySQL with Homebrew"; exit 1; }
  sleep 10
done
prefix=$(brew --prefix mysql@8.4)
data="$RUNNER_TEMP/mysql-data"
sock="$RUNNER_TEMP/mysql.sock"
"$prefix/bin/mysqld" --no-defaults --initialize-insecure --datadir="$data" > "$RUNNER_TEMP/mysql-init.log" 2>&1
nohup "$prefix/bin/mysqld" --no-defaults --datadir="$data" --socket="$sock" --port=3306 --bind-address=127.0.0.1 \
  --mysqlx=OFF --character-set-server=utf8mb4 --collation-server=utf8mb4_0900_ai_ci --skip-log-bin \
  --innodb-flush-log-at-trx-commit=0 > "$RUNNER_TEMP/mysql.log" 2>&1 &
for _ in $(seq 120); do
  "$prefix/bin/mysqladmin" --no-defaults --socket="$sock" -uroot ping > /dev/null 2>&1 && break
  sleep 1
done
"$prefix/bin/mysql" --no-defaults --socket="$sock" -uroot <<'SQL'
ALTER USER 'root'@'localhost' IDENTIFIED BY 'test';
CREATE USER 'root'@'127.0.0.1' IDENTIFIED BY 'test';
GRANT ALL PRIVILEGES ON *.* TO 'root'@'127.0.0.1' WITH GRANT OPTION;
FLUSH PRIVILEGES;
SQL
echo "MySQL $("$prefix/bin/mysqld" --version)"
