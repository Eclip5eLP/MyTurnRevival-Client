#!/usr/bin/env bash
# Set up this machine (a fresh Linux VPS with systemd) as a regional game node.
# Central needs nothing per node: the node says hello with its id + the shared secret and central starts routing players to it.
#
#   sudo ./setup-node.sh --id eu --central central.example.com:10821 --secret '...' \
#        --region EU --ws-url wss://eu.example.com/ws --data node-data.tar.gz --binary ./myturn-server
#
# Required
#   --id ID             unique node name (a-z 0-9 _ -, max 32). Reusing an id replaces that node's link on central.
#   --central HOST:PORT central's cluster port (MT_CLUSTER_LISTEN_PORT, default 10821)
#   --secret SECRET     the shared MT_CLUSTER_SECRET (or export MT_CLUSTER_SECRET; keeps it out of the shell history)
#   --data FILE|URL     tarball from pack-node-data.sh (config tables the battle engine reads)
#   --ws-url URL        wss://... clients use to reach this node (Cloudflare / tunnel / reverse proxy), and/or
#   --public-host IP    plain-TCP address clients use (with --public-port, default = game port)
# Binary (one of)
#   --binary FILE       a Linux build of myturn-server
#   (default)           build with cargo from the server-rs folder this script lives in
# Optional
#   --region CSV        continents served, e.g. EU or NA,SA        --countries CSV   e.g. DE,FR
#   --max-battles N     battles hosted at once (default 400)
#   --game-port N (10820)  --ws-port N (10822)  --public-port N
#   --firewall          open the game + ws ports (ufw or firewalld); leave off behind a tunnel
#   --dir PATH (/opt/myturn-node)   --user NAME (myturn)
set -euo pipefail

die()  { echo "error: $*" >&2; exit 1; }
info() { echo "==> $*"; }

ID= CENTRAL= SECRET="${MT_CLUSTER_SECRET:-}" DATA= WS_URL= PUB_HOST= PUB_PORT= REGION= COUNTRIES=
MAXB= GAME_PORT=10820 WS_PORT=10822 BIN= FIREWALL=0 DIR=/opt/myturn-node SVC_USER=myturn
SRC="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

while [ $# -gt 0 ]; do
  case "$1" in
    --id) ID=$2; shift 2;;            --central) CENTRAL=$2; shift 2;;
    --secret) SECRET=$2; shift 2;;    --data) DATA=$2; shift 2;;
    --ws-url) WS_URL=$2; shift 2;;    --public-host) PUB_HOST=$2; shift 2;;
    --public-port) PUB_PORT=$2; shift 2;;
    --region) REGION=$2; shift 2;;    --countries) COUNTRIES=$2; shift 2;;
    --max-battles) MAXB=$2; shift 2;;
    --game-port) GAME_PORT=$2; shift 2;;  --ws-port) WS_PORT=$2; shift 2;;
    --binary) BIN=$2; shift 2;;       --firewall) FIREWALL=1; shift;;
    --dir) DIR=$2; shift 2;;          --user) SVC_USER=$2; shift 2;;
    -h|--help) sed -n '2,/^set -euo/p' "$0" | sed '$d' | sed 's/^# \{0,1\}//'; exit 0;;
    *) die "unknown option: $1 (try --help)";;
  esac
done

# ---- validate ----
[ "$(id -u)" = 0 ] || die "run as root (sudo)"
command -v systemctl >/dev/null || die "systemd is required"
[[ "$ID" =~ ^[a-z0-9][a-z0-9_-]{0,31}$ ]] || die "--id must be 1-32 chars of a-z 0-9 _ - (got '$ID')"
[[ "$CENTRAL" =~ ^[^:/[:space:]]+:[0-9]+$ ]] || die "--central must be HOST:PORT"
[ -n "$SECRET" ] || die "--secret (or MT_CLUSTER_SECRET) is required"
[ -n "$DATA" ] || die "--data is required (build it with pack-node-data.sh)"
[ -n "$WS_URL$PUB_HOST" ] || die "give --ws-url and/or --public-host so clients know where to connect"
[ -z "$WS_URL" ] || [[ "$WS_URL" =~ ^wss?:// ]] || die "--ws-url must start with ws:// or wss://"
[[ "$SECRET" != *[[:space:]\"\'\\\$\`]* ]] || die "the secret must not contain whitespace, quotes, \\ \$ or \`"
if [ -n "$WS_URL" ] && [ -z "$PUB_HOST" ]; then PUB_HOST=127.0.0.1; fi   # the app's relay marker, as in CLUSTER.md
[ -n "$PUB_PORT" ] || PUB_PORT=$GAME_PORT

# ---- binary ----
mkdir -p "$DIR"
if [ -n "$BIN" ]; then
  [ -f "$BIN" ] || die "--binary $BIN not found"
  install -m 0755 "$BIN" "$DIR/myturn-server.new"
else
  CARGO="$(command -v cargo || true)"
  [ -n "$CARGO" ] || CARGO="$(ls /root/.cargo/bin/cargo "/home/${SUDO_USER:-}/.cargo/bin/cargo" 2>/dev/null | head -1 || true)"
  [ -n "$CARGO" ] || die "no cargo found: install Rust (https://rustup.rs) or pass --binary"
  [ -f "$SRC/Cargo.toml" ] || die "no Cargo.toml in $SRC: pass --binary"
  info "building (release, a few minutes)"
  (cd "$SRC" && "$CARGO" build --release)
  install -m 0755 "$SRC/target/release/myturn-server" "$DIR/myturn-server.new"
fi

# ---- user, data ----
id "$SVC_USER" >/dev/null 2>&1 || useradd --system --home "$DIR" --shell /usr/sbin/nologin "$SVC_USER"
info "unpacking game data"
TMP="$(mktemp -d)"; trap 'rm -rf "$TMP"' EXIT
case "$DATA" in
  http://*|https://*) command -v curl >/dev/null || die "curl is needed for a URL"; curl -fsSL "$DATA" -o "$TMP/data.tgz"; DATA="$TMP/data.tgz";;
  *) [ -f "$DATA" ] || die "--data $DATA not found";;
esac
rm -rf "$DIR/root.new"; mkdir -p "$DIR/root.new"
tar xzf "$DATA" -C "$DIR/root.new"
[ -f "$DIR/root.new/config.json" ] && [ -d "$DIR/root.new/build/extracted/2.1/cfg/TextAsset" ] || die "the data tarball is incomplete"
rm -rf "$DIR/root"; mv "$DIR/root.new" "$DIR/root"
mv -f "$DIR/myturn-server.new" "$DIR/myturn-server"
mkdir -p "$DIR/data"

# ---- settings (.env is 600; the unit points at it) ----
info "writing $DIR/.env"
umask 077
{
  echo "MT_CLUSTER_ROLE=node"
  echo "MT_NODE_ID=$ID"
  echo "MT_NODE_CENTRAL_ADDR=$CENTRAL"
  echo "MT_CLUSTER_SECRET=$SECRET"
  echo "MT_NODE_PUBLIC_HOST=$PUB_HOST"
  echo "MT_NODE_PUBLIC_GAME_PORT=$PUB_PORT"
  [ -z "$WS_URL" ]    || echo "MT_NODE_PUBLIC_WS_URL=$WS_URL"
  [ -z "$REGION" ]    || echo "MT_NODE_REGION_CONTINENTS=$REGION"
  [ -z "$COUNTRIES" ] || echo "MT_NODE_REGION_COUNTRIES=$COUNTRIES"
  [ -z "$MAXB" ]      || echo "MT_NODE_MAX_BATTLES=$MAXB"
  echo "MT_GAME_PORT=$GAME_PORT"
  echo "MT_WS_PORT=$WS_PORT"
  echo "MT_REPO_ROOT=$DIR/root"
  echo "MT_ECONOMY_FILE=$DIR/root/economy.json"
  echo "MT_DATA_DIR=$DIR/data"
} > "$DIR/.env"
umask 022
chown -R "$SVC_USER" "$DIR/data"
chown "$SVC_USER" "$DIR/.env"; chmod 600 "$DIR/.env"
chmod -R a+rX "$DIR/root"

# ---- service ----
UNIT="myturn-node-$ID"
cat > "/etc/systemd/system/$UNIT.service" <<EOF
[Unit]
Description=MyTurn regional node ($ID)
After=network-online.target
Wants=network-online.target

[Service]
User=$SVC_USER
WorkingDirectory=$DIR
Environment=MT_ENV_FILE=$DIR/.env
ExecStart=$DIR/myturn-server
Restart=always
RestartSec=3
LimitNOFILE=65536
NoNewPrivileges=true
ProtectSystem=full
ProtectHome=true

[Install]
WantedBy=multi-user.target
EOF

# ---- firewall (opt-in) ----
if [ "$FIREWALL" = 1 ]; then
  if command -v ufw >/dev/null && ufw status 2>/dev/null | grep -q "Status: active"; then
    ufw allow "$GAME_PORT/tcp" >/dev/null; ufw allow "$WS_PORT/tcp" >/dev/null; info "ufw: opened $GAME_PORT, $WS_PORT"
  elif command -v firewall-cmd >/dev/null && firewall-cmd --state >/dev/null 2>&1; then
    firewall-cmd --permanent --add-port="$GAME_PORT/tcp" --add-port="$WS_PORT/tcp" >/dev/null; firewall-cmd --reload >/dev/null; info "firewalld: opened $GAME_PORT, $WS_PORT"
  else
    echo "warning: --firewall given but neither an active ufw nor firewalld was found; open $GAME_PORT/tcp and $WS_PORT/tcp yourself" >&2
  fi
fi

# ---- can we reach central? ----
CH="${CENTRAL%:*}"; CP="${CENTRAL##*:}"
if timeout 5 bash -c "exec 3<>/dev/tcp/$CH/$CP" 2>/dev/null; then info "central $CENTRAL is reachable"
else echo "warning: cannot reach $CENTRAL from here: open that port on central's firewall for this machine's IP (the node keeps retrying)" >&2; fi

# ---- start and wait for the link ----
systemctl daemon-reload
systemctl enable "$UNIT" >/dev/null 2>&1
systemctl restart "$UNIT"
info "waiting for the link to central"
SINCE="$(date '+%Y-%m-%d %H:%M:%S')"
for _ in $(seq 1 20); do
  sleep 1
  systemctl is-active --quiet "$UNIT" || { journalctl -u "$UNIT" --since "$SINCE" --no-pager | tail -15; die "the service stopped; see the log above"; }
  if journalctl -u "$UNIT" --since "$SINCE" --no-pager 2>/dev/null | grep -q "linked to central"; then
    info "node '$ID' is linked to central. Logs: journalctl -u $UNIT -f"
    exit 0
  fi
done
journalctl -u "$UNIT" --since "$SINCE" --no-pager | tail -10
die "no link after 20 s. Check --central, the secret and central's firewall; the service keeps retrying (journalctl -u $UNIT -f)"
