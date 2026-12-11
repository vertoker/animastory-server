# HTTPS deployment

The development service binds to loopback port 5087. After DNS points to the ingress, run the installer as a server administrator from the repository:

```sh
sudo sh deploy/enable-https.sh
```

The installer uses the existing `/var/lib/letsencrypt/vertoker-subdomains` webroot and Certbot's shared Nginx reload hook. It validates Nginx before each reload, verifies the served certificate and health response, and exercises the renewal and deploy hook in a dry run. The same setup can be performed manually below.

## Issue a dedicated certificate

```sh
sudo install -m 0644 deploy/nginx-http.conf /etc/nginx/sites-available/animastory-http
sudo ln -sfn /etc/nginx/sites-available/animastory-http /etc/nginx/sites-enabled/animastory-http
sudo nginx -t
sudo systemctl reload nginx

sudo certbot certonly --webroot -w /var/lib/letsencrypt/vertoker-subdomains \
    --cert-name animastory.vertoker.net -d animastory.vertoker.net \
    --keep-until-expiring --non-interactive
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
sudo systemctl enable --now certbot.timer
systemctl is-active certbot.timer
sudo certbot renew --cert-name animastory.vertoker.net --dry-run --run-deploy-hooks
```

Run the client protocol and media probes against the HTTPS origin, with the instance token in the environment. For a direct Android check, pass `-DirectHttps` to `tests/usb-project-sync.ps1` in the client repository. USB runs the instrumentation. Project data travels to and from the public HTTPS origin without an ADB reverse or SSH port forward.
