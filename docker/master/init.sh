#!/bin/bash
# Runs once, when the source server starts with an empty data volume.

set -eu

: "${MYSQL_ROOT_PASSWORD:?MYSQL_ROOT_PASSWORD is required}"
: "${MYSQL_DATABASE:?MYSQL_DATABASE is required}"
: "${MYSQL_APP_USER:?MYSQL_APP_USER is required}"
: "${MYSQL_APP_PASSWORD:?MYSQL_APP_PASSWORD is required}"
: "${REPL_USER:?REPL_USER is required}"
: "${REPL_PASS:?REPL_PASS is required}"

# Escapes a value for a single-quoted SQL string.
sql_escape() {
  printf '%s' "$1" | sed -e 's/\\/\\\\/g' -e "s/'/''/g"
}

APP_USER_SQL=$(sql_escape "$MYSQL_APP_USER")
APP_PASSWORD_SQL=$(sql_escape "$MYSQL_APP_PASSWORD")
REPL_USER_SQL=$(sql_escape "$REPL_USER")
REPL_PASS_SQL=$(sql_escape "$REPL_PASS")

# In GRANT, "_" matches any character unless it is escaped.
DATABASE_PATTERN=$(printf '%s' "$MYSQL_DATABASE" | sed 's/_/\\_/g')

MYSQL_PWD="$MYSQL_ROOT_PASSWORD" mysql --protocol=socket -uroot "$MYSQL_DATABASE" <<SQL
ALTER DATABASE \`${MYSQL_DATABASE}\` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;

CREATE USER IF NOT EXISTS '${APP_USER_SQL}'@'%' IDENTIFIED BY '${APP_PASSWORD_SQL}';
GRANT ALL PRIVILEGES ON \`${DATABASE_PATTERN}\`.* TO '${APP_USER_SQL}'@'%';

CREATE USER IF NOT EXISTS '${REPL_USER_SQL}'@'%' IDENTIFIED BY '${REPL_PASS_SQL}';
GRANT REPLICATION SLAVE ON *.* TO '${REPL_USER_SQL}'@'%';
SQL
