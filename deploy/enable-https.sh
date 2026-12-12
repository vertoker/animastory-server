#!/bin/sh
set -eu

if [ "$(id -u)" != 0 ]; then
    echo 'Run this script as a server administrator with sudo.' >&2
    exit 1
fi

cd "$(dirname "$0")"
domain=animastory.vertoker.net
webroot=/var/lib/letsencrypt/vertoker-subdomains
if [ ! -d "$webroot" ] || [ ! -x /etc/letsencrypt/renewal-hooks/deploy/reload-nginx.sh ]; then
    echo 'The shared Certbot webroot or Nginx deploy hook was not found.' >&2
    exit 1
fi

enable_site() {
    template=$1
    available=/etc/nginx/sites-available/$2
    enabled=/etc/nginx/sites-enabled/$2

    if [ -e "$available" ] || [ -L "$available" ]; then
        if [ -L "$available" ] || ! cmp -s "$template" "$available"; then
            echo "Review the existing configuration at $available before running this script." >&2
            return 1
        fi
    else
        install -m 0644 "$template" "$available"
    fi

    added=no
    if [ -e "$enabled" ] || [ -L "$enabled" ]; then
        if [ "$(readlink "$enabled" || true)" != "$available" ]; then
            echo "Review the existing configuration at $enabled before running this script." >&2
            return 1
        fi
    else
        ln -s "$available" "$enabled"
        added=yes
    fi

    if ! nginx -t; then
        if [ "$added" = yes ]; then rm -- "$enabled"; fi
        return 1
    fi
    systemctl reload nginx
}

enable_site nginx-http.conf animastory-http
certbot certonly --webroot -w "$webroot" --cert-name "$domain" -d "$domain" --keep-until-expiring --non-interactive
enable_site nginx-https.conf animastory-https

ready=no
for attempt in $(seq 1 30); do
    if curl --noproxy '*' --fail --silent --max-time 3 --resolve "$domain:443:127.0.0.1" "https://$domain/health"; then
        ready=yes
        break
    fi
    sleep 1
done
if [ "$ready" != yes ]; then
    echo 'HTTPS health check failed after waiting for Nginx reload.' >&2
    exit 1
fi
printf '\n'
systemctl enable --now certbot.timer
certbot renew --cert-name "$domain" --dry-run --run-deploy-hooks
