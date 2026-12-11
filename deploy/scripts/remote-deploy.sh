#!/usr/bin/env bash
# Ruleaza PE masina din cloud (trimis prin SSH de pipeline-ul CD):
#   ssh root@host "IMAGE_TAG=<sha> GHCR_USER=<user> GHCR_TOKEN=<token> bash -s" < remote-deploy.sh
# Descarca imaginile noi si reporneste doar serviciile care s-au schimbat.
set -euo pipefail
cd /opt/app

if [ -n "${GHCR_TOKEN:-}" ]; then
  echo "$GHCR_TOKEN" | docker login ghcr.io -u "$GHCR_USER" --password-stdin
fi

if grep -q '^IMAGE_TAG=' .env; then
  sed -i "s/^IMAGE_TAG=.*/IMAGE_TAG=${IMAGE_TAG}/" .env
else
  echo "IMAGE_TAG=${IMAGE_TAG}" >> .env
fi

docker compose --env-file .env pull
docker compose --env-file .env up -d
docker image prune -f > /dev/null
docker compose --env-file .env ps
