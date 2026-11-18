#!/bin/sh
# One-time setup of a fresh Ubuntu server (e.g. Hostinger VPS). Run as root:
#   sh setup-vps.sh
# Installs Docker, opens only SSH/HTTP/HTTPS in the firewall, and turns on automatic security updates.
set -eu

if [ "$(id -u)" -ne 0 ]; then echo "Run as root (sudo sh setup-vps.sh)" >&2; exit 1; fi

echo "Updating the system…"
apt-get update
DEBIAN_FRONTEND=noninteractive apt-get -y upgrade
DEBIAN_FRONTEND=noninteractive apt-get -y install ca-certificates curl git ufw unattended-upgrades

if ! command -v docker > /dev/null; then
  echo "Installing Docker (official repository)…"
  install -m 0755 -d /etc/apt/keyrings
  curl -fsSL https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
  chmod a+r /etc/apt/keyrings/docker.asc
  . /etc/os-release
  echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/ubuntu ${VERSION_CODENAME} stable" \
    > /etc/apt/sources.list.d/docker.list
  apt-get update
  DEBIAN_FRONTEND=noninteractive apt-get -y install docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin
fi
systemctl enable --now docker

echo "Firewall: allow SSH, HTTP, HTTPS only…"
ufw allow OpenSSH
ufw allow 80/tcp
ufw allow 443/tcp
ufw allow 443/udp
ufw --force enable

echo "Automatic security updates…"
dpkg-reconfigure -f noninteractive unattended-upgrades

echo
echo "Server ready. Next:"
echo "  git clone https://github.com/<owner>/erp-everest.git /opt/everest"
echo "  cd /opt/everest/deploy && cp .env.example .env && nano .env"
echo "  ./deploy.sh"
