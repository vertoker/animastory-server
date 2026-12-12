# Animastory Server collaborative prototype

## Goal

Two [Animastory clients](https://github.com/vertoker/animastory) share a Markdown script and clip links. The server persists collaborative state so a fresh client can resume after a restart.

## Architecture

- ASP.NET Core on .NET 10 hosts Bit.Bcrdt documents over WebSocket. The prototype uses an on-disk document store.
- The listener binds to loopback. A TLS reverse proxy can terminate public HTTPS. The prototype requires a randomly generated bearer token before opening a document connection. Project IDs use lowercase ASCII slugs so they are safe as route and storage keys. Script content and clip names support Unicode.
- The test service has its own Linux user unit and data directory. Supply the token through a user-readable-only environment file.
- The next milestone adds OpenID Connect, invitations and per-device sessions. Large media transfers will use a separate HTTP queue with tus uploads and range downloads.

## Acceptance checks

- Invalid credentials are rejected at the WebSocket handshake.
- Two connected replicas merge text and preserve clip links.
- A returning client receives missed operations. A fresh client reads the document after a server restart.
- The public hostname must present a certificate for that hostname before using it as a client origin.

