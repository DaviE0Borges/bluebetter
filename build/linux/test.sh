#!/usr/bin/env bash
# Runs a command with a private system bus and a real PulseAudio that has no hardware behind it.
# Only for containers: it never touches the host's Bluetooth or audio.
set -euo pipefail

if [ ! -f /.dockerenv ] && [ -z "${GITHUB_ACTIONS:-}" ]; then
  echo "Run this in a container: it starts its own bus and audio server." >&2
  exit 1
fi

export XDG_RUNTIME_DIR HOME
XDG_RUNTIME_DIR=$(mktemp -d)
HOME=$(mktemp -d)

cat > "$XDG_RUNTIME_DIR/bus.conf" <<'EOF'
<!DOCTYPE busconfig PUBLIC "-//freedesktop//DTD D-Bus Bus Configuration 1.0//EN" "http://www.freedesktop.org/standards/dbus/1.0/busconfig.dtd">
<busconfig>
  <type>session</type>
  <listen>unix:tmpdir=/tmp</listen>
  <policy context="default">
    <allow send_destination="*" eavesdrop="true"/>
    <allow eavesdrop="true"/>
    <allow own="*"/>
  </policy>
</busconfig>
EOF
start_bus() { dbus-daemon --config-file="$XDG_RUNTIME_DIR/bus.conf" --fork --print-address; }
DBUS_SYSTEM_BUS_ADDRESS=$(start_bus)
DBUS_SESSION_BUS_ADDRESS=$(start_bus)
export DBUS_SYSTEM_BUS_ADDRESS DBUS_SESSION_BUS_ADDRESS

export PULSE_SERVER="unix:$XDG_RUNTIME_DIR/pulse.sock"
pulseaudio -n --daemonize=yes --exit-idle-time=-1 --log-level=error \
  --load="module-native-protocol-unix socket=$XDG_RUNTIME_DIR/pulse.sock auth-anonymous=1" \
  --load="module-null-sink sink_name=one sink_properties=device.description='Output\ one'" \
  --load="module-null-sink sink_name=two sink_properties=device.description='Output\ two'" \
  --load="module-virtual-source source_name=mic master=two.monitor source_properties=device.description='Microphone'"

"$@"
