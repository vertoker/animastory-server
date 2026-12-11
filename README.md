# AnimaStory Server

The self-hosted collaboration server for [AnimaStory](https://github.com/vertoker/animastory).

## Run the prototype

Use the .NET 10 SDK. Supply `ANIMASTORY_TOKEN` as a random secret of at least 32 characters and optionally `ANIMASTORY_DATA` as the document store path.

```sh
dotnet run --project src/AnimaStory.Server --no-launch-profile
```

The service listens on `127.0.0.1:5087`. Check `GET /health` and enter the address and token in the client. A remote workstation can reach the prototype using an SSH local port forward. Use a valid TLS reverse proxy for HTTPS. The token grants access to the prototype instance. Use a dedicated test instance and sample projects.

[Prototype plan](docs/prototype-plan.md)


[HTTPS deployment](docs/https-deployment.md)
