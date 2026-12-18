FROM mysql:8.0
COPY my.cnf /etc/mysql/conf.d/my.cnf
COPY --chmod=755 init.sh /docker-entrypoint-initdb.d/init.sh