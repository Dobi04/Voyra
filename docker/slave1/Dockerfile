FROM mysql:8.0
COPY my.cnf /etc/mysql/conf.d/my.cnf
COPY --chmod=644 init.sql /docker-entrypoint-initdb.d/init.sql
