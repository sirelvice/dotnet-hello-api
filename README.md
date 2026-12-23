# dotnet-hello-api

[![CI](https://github.com/sirelvice/dotnet-hello-api/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/sirelvice/dotnet-hello-api/actions/workflows/ci.yml?query=branch%3Amain)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/download/dotnet/10.0)

A small ASP.NET Core Minimal API on .NET 10. It shows practical backend engineering, including typed contracts, validation, health checks, structured logging, containerisation and automated testing, without extra architectural layers.

**Want to try it out?** See the [Getting started guide](docs/getting-started.md).

## Features

- **Typed API:** Minimal API endpoints with named response types and an OpenAPI document.
- **Input validation:** an optional personalised greeting with Unicode-aware rules.
- **Standard errors:** RFC 9457 Problem Details for errors, when the client accepts JSON.
- **Configuration:** a default greeting that is validated when the app starts.
- **Operations:** liveness and readiness health checks, JSON logs and a `traceresponse` header.
- **Container:** a non-root image on the Ubuntu chiseled ASP.NET Core runtime.
- **Quality gates:** integration tests with coverage, and CI on Linux, Windows and the container image.
- **Supply chain:** NuGet audit, a container vulnerability scan and an SBOM in every CI run.

## API

| Method | Route | Description |
| --- | --- | --- |
| `GET` | `/` | Basic API information |
| `GET` | `/api/hello` | A default or personalised greeting |
| `GET` | `/health/live` | Liveness check |
| `GET` | `/health/ready` | Readiness check |

## Documentation

- [Getting started](docs/getting-started.md): run the API locally or in Docker and try it out
- [API reference](docs/api-reference.md): endpoints, validation, errors and configuration
- [Deployment](docs/deployment.md): container behaviour, configuration, health checks and logs
- [Architecture](docs/architecture.md): how the app is structured, and why
- [Development](docs/development.md): build, test, coverage, CI and dependency updates
- [Releasing](docs/releasing.md): versioning and the release checklist
- [Learning toolkit](docs/learning-toolkit.md): the original capstone write-up

## Background

This project started as a beginner learning capstone and is being developed into a small reference implementation of a .NET backend service. The original write-up is kept in the [learning toolkit](docs/learning-toolkit.md).

## Licence

Released under the [MIT licence](LICENSE).
