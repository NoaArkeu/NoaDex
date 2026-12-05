#!/bin/sh
set -e

RELAY_SERVER="${RELAY_SERVER:-lan.pdmx.net:11451}"

echo "[lan-play] relay server: ${RELAY_SERVER}"

if [ -n "${NETIF}" ]; then
    echo "[lan-play] netif: ${NETIF}"
    exec /usr/local/bin/lan-play --relay-server-addr "${RELAY_SERVER}" --netif "${NETIF}"
fi

exec /usr/local/bin/lan-play --relay-server-addr "${RELAY_SERVER}"
