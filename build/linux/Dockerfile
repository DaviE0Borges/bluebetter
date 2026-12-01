# Everything needed to build and test the Linux app, with no Bluetooth hardware.
FROM archlinux:base-devel
RUN pacman -Syu --noconfirm --needed \
      dotnet-sdk nodejs npm gtk4 webkitgtk-6.0 libpulse pulseaudio dbus bluez \
      python-dbusmock python-dbus-next xorg-server-xvfb xdotool imagemagick ttf-dejavu desktop-file-utils icu adwaita-icon-theme \
      gtk4-layer-shell sway waybar grim wtype python-pywayland wayland wlr-protocols \
  && pacman -Scc --noconfirm
RUN dbus-uuidgen --ensure && dbus-uuidgen --ensure=/etc/machine-id
RUN useradd --create-home builder
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
