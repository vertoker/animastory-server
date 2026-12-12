# Animastory Server

The self-hosted collaboration server for [Animastory](https://github.com/vertoker/animastory).

## Run the prototype

Use the .NET 10 SDK. Supply `ANIMASTORY_TOKEN` as a random secret of at least 32 characters and optionally `ANIMASTORY_DATA` as the document store path.

```sh
dotnet run --project src/Animastory.Server --no-launch-profile
```

The service listens on `127.0.0.1:5087`. Check `GET /health` and enter the address and token in the client. A remote workstation can reach the prototype using an SSH local port forward. Use a valid TLS reverse proxy for HTTPS. The token grants access to the prototype instance. Use a dedicated test instance and sample projects.

[Prototype plan](docs/prototype-plan.md)


[HTTPS deployment](docs/https-deployment.md)

## Project media

The authenticated `/api/projects/{id}/media/{sha256}` route stores immutable media per project. `HEAD` reports upload progress, bounded `PATCH` requests resume uploads, and `GET` supports HTTP byte ranges. A file becomes available after SHA-256 verification. Keep the `media/` directory within `ANIMASTORY_DATA` when backing up a project.

Set `ANIMASTORY_URL` and `ANIMASTORY_TOKEN`, then run `./tests/media-smoke.ps1` to exercise authorization, resume, digest verification and byte ranges against a running server.

## Durable checkpoint

An authenticated `GET /api/session/{id}` advertises `checkpoint: 1`. An authenticated `GET /api/session/{id}/checkpoint` returns `application/octet-stream` with `Cache-Control: no-store`: the raw `BcrdtSnapshot.Encode()` bytes, containing the state vector and deletion set. This is a frontier token for comparing replicas, not a document backup. Invalid credentials receive 401 and an invalid project ID receives 400.

The host captures the frontier under its document lock, then waits for the store to flush. It reloads the stored document and verifies that the stored state covers both the captured vector and deletions before returning the token; if it does not, the request returns 503. Concurrent later changes need not be included. A successful response proves the captured frontier reached this server's configured file store; it does not prove that a client update has reached the server or that any external backup exists. Verification currently replays the stored document per request, so clients should not poll aggressively.

To run the isolated checkpoint smoke test, stop any service using loopback port 5087, then run:

```sh
dotnet build src/Animastory.Server
dotnet run --project tests/CheckpointSmoke -- src/Animastory.Server/bin/Debug/net10.0/Animastory.Server.dll
```

The test starts its own server with a temporary data directory, checks authentication and deletion-aware checkpoints, kills the test server, and verifies the checkpoint after a restart.
The opt-in collaboration load test creates a separate project on the selected server. Set ANIMASTORY_TEST_ORIGIN to an HTTPS origin or a loopback HTTP origin and ANIMASTORY_TEST_TOKEN to that server token, then run dotnet run --project tests/CollaborationLoad. It connects 10 clients, checks 500 concurrent edits and verifies convergence with a fresh client. The test project remains on the server.
For a local 128 MiB resumable media test, build the server and run python tests/media-load.py src/Animastory.Server/bin/Debug/net10.0/Animastory.Server.dll. It starts a short-lived server on loopback port 5087, creates temporary data and removes it after the run. The port must be free.
