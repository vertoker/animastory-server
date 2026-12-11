# HTTPS deployment

The development service binds to loopback port 5087. Use the same Certbot webroot and renewal timer as the other subdomains on this host. Run these commands from the repository as a server administrator after DNS points to the ingress.

## Issue a dedicated certificate

```sh
sudo install -m 0644 deploy/nginx-http.conf /etc/nginx/sites-available/animastory-http
sudo ln -sfn /etc/nginx/sites-available/animastory-http /etc/nginx/sites-enabled/animastory-http
sudo nginx -t
sudo systemctl reload nginx

sudo certbot certonly --webroot -w /var/lib/letsencrypt/vertoker-subdomains \
    --cert-name animastory.vertoker.net -d animastory.vertoker.net \
    --deploy-hook "systemctl reload nginx" --non-interactive
```

## Enable the HTTPS proxy

```sh
sudo install -m 0644 deploy/nginx-https.conf /etc/nginx/sites-available/animastory-https
sudo ln -sfn /etc/nginx/sites-available/animastory-https /etc/nginx/sites-enabled/animastory-https
sudo nginx -t
sudo systemctl reload nginx
curl --fail https://animastory.vertoker.net/health
```

The existing `certbot.timer` reads the new certificate's renewal configuration. Verify that it is active and exercise renewal for this certificate specifically:

```sh
systemctl is-active certbot.timer
sudo certbot renew --cert-name animastory.vertoker.net --dry-run
```

Run the client protocol probe against the HTTPS origin, with the instance token in the environment. The probe checks unauthorized WebSocket rejection, live edits, reconnection, and shared clip links.
