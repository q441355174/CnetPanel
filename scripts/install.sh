#!/usr/bin/env sh
set -eu

PREFIX=${PREFIX:-/opt/netpanel}
ETC_ROOT=${ETC_ROOT:-/etc/netpanel}
DATA_ROOT=${DATA_ROOT:-/var/lib/netpanel}
LOG_ROOT=${LOG_ROOT:-/var/log/netpanel}
RUN_ROOT=${RUN_ROOT:-/run/netpanel}
SYSTEMD_UNIT_DIR=${SYSTEMD_UNIT_DIR:-/etc/systemd/system}
DAEMON_USER=${DAEMON_USER:-root}
DAEMON_GROUP=${DAEMON_GROUP:-netpanel}

if ! getent group "$DAEMON_GROUP" >/dev/null 2>&1; then
  groupadd --system "$DAEMON_GROUP"
fi

install -d "$PREFIX/daemon" "$PREFIX/web" "$ETC_ROOT/secrets/data-protection" "$DATA_ROOT/apps" "$LOG_ROOT"
install -d -m 0750 -o "$DAEMON_USER" -g "$DAEMON_GROUP" "$RUN_ROOT"
install -m 0700 -d "$ETC_ROOT/secrets"
: > "$LOG_ROOT/daemon.log"
chmod 0600 "$LOG_ROOT/daemon.log"

if [ ! -f "$ETC_ROOT/secrets/master.key" ]; then
  umask 077
  dd if=/dev/urandom of="$ETC_ROOT/secrets/master.key" bs=32 count=1 >/dev/null 2>&1
fi
chmod 0600 "$ETC_ROOT/secrets/master.key"
chmod 0700 "$ETC_ROOT/secrets/data-protection"

install -m 0644 "$(dirname "$0")/netpanel-daemon.service" "$SYSTEMD_UNIT_DIR/netpanel-daemon.service"
sed -i "s|__PREFIX__|$PREFIX|g; s|__DAEMON_USER__|$DAEMON_USER|g; s|__DAEMON_GROUP__|$DAEMON_GROUP|g" "$SYSTEMD_UNIT_DIR/netpanel-daemon.service"

if command -v restorecon >/dev/null 2>&1; then
  restorecon -R "$PREFIX" "$ETC_ROOT" "$DATA_ROOT" "$LOG_ROOT" "$RUN_ROOT" || true
fi

if command -v systemctl >/dev/null 2>&1; then
  systemctl daemon-reload
  systemctl enable netpanel-daemon.service
fi

printf 'NetPanel installation directories and daemon unit prepared.\n'
