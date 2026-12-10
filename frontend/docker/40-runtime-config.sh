#!/bin/sh
# Writes the runtime config so one image can point at any backend: docker run -e API_BASE_URL=https://api.example.com ...
set -e
cat > /usr/share/nginx/html/config.js <<EOT
window.__APP_CONFIG__ = { API_BASE_URL: "${API_BASE_URL:-http://localhost:8080}" };
EOT
