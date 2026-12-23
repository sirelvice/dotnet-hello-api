# Architecture

This guide explains how HelloApi is built and why. For endpoint details, see the [API reference](api-reference.md). For runtime settings, see [Deployment](deployment.md).

## Purpose and scope

HelloApi is a small, stateless HTTP API. It returns basic information about itself and a greeting, and it provides health checks for the platform that runs it. It has no database, external services, authentication or background work.

The project is a reference for the practices around a backend service: typed contracts, validation, configuration, error handling, logging, health checks, containerisation and automated checks. The application code is kept as small as those practices allow.

## Overview

```mermaid
flowchart LR
    client([HTTP client]) -->|HTTP on port 8080| kestrel

    subgraph container [Container: non-root, Production]
        kestrel[Kestrel web server] --> pipeline[Middleware pipeline]
        pipeline --> endpoints[Endpoints]
        config[(appsettings.json and<br/>environment variables)] -.-> endpoints
    end

    platform([Hosting platform]) -->|/health/live and /health/ready| kestrel
    pipeline -.->|JSON logs on stdout| platform
```

There is one process with one HTTP listener. TLS, scaling and log storage are left to the hosting platform.

## Code structure

All application code is in [`src/HelloApi`](../src/HelloApi):

| File | Responsibility |
| --- | --- |
| [`Program.cs`](../src/HelloApi/Program.cs) | Registers services, builds the middleware pipeline, maps endpoints and runs the app |
| [`HelloEndpoints.cs`](../src/HelloApi/HelloEndpoints.cs) | Maps `/` and `/api/hello`, and validates the `name` parameter |
| [`ApiResponses.cs`](../src/HelloApi/ApiResponses.cs) | Response records: `StatusResponse` and `GreetingResponse` |
| [`GreetingOptions.cs`](../src/HelloApi/GreetingOptions.cs) | The `Greeting` configuration section and its validation rules |
| `appsettings*.json` | Logging settings for each environment |

The tests are in [`tests/HelloApi.Tests`](../tests/HelloApi.Tests). They host the real app in memory, so they test the same pipeline that runs in production.

## Request lifecycle

ASP.NET Core adds routing at the start of the pipeline, so the endpoint is known before the other middleware runs. Each request then passes through:

1. **Trace context.** ASP.NET Core starts an activity for the request. It continues the caller's trace only if the `traceparent` header is one that .NET can parse; otherwise it starts a new trace. A small middleware adds the activity ID to the response as the `traceresponse` header when the response starts.
2. **Request logging.** `HttpLogging` writes one entry per request when it ends, with the method, path, status code and duration. Health check endpoints opt out.
3. **Exception handling.** `UseExceptionHandler` turns an unhandled exception into a `500` response, with a Problem Details body when the client accepts JSON. The exception is logged, but not returned.
4. **Status code pages.** `UseStatusCodePages` gives empty error responses, such as `404` and `405`, a Problem Details body when the client accepts JSON, or a short plain-text body otherwise.
5. **Development tools.** In Development only, the OpenAPI document and Swagger UI are mapped.
6. **Endpoint.** The endpoint runs and returns a typed result.

## Validation and response contracts

Endpoints return `TypedResults`, and the handler's return type lists every result it can produce, for example `Results<Ok<GreetingResponse>, ValidationProblem>`. This lets the compiler check the handlers and lets OpenAPI describe each response without extra attributes.

`GET /api/hello` validates the optional `name` parameter in the handler. It rejects repeated values, control and bidirectional formatting characters, empty values and names over 100 Unicode characters. Each failure returns a `400` validation Problem Details response. The rules are in plain code because there is one parameter. A validation library would add more than it saves.

## Configuration

Settings use standard ASP.NET Core configuration: `appsettings.json`, then `appsettings.{Environment}.json`, then environment variables and command-line arguments.

`GreetingOptions` is bound from the `Greeting` section. Data annotations validate it, and `ValidateOnStart` runs that validation when the host starts. Invalid configuration stops the app before it accepts requests. The host logs the error, `Program.cs` writes a short diagnostic to standard error, and the process exits with code `1`. The diagnostic has three lines: what failed, the cause, and the exception types. Known causes, such as invalid options, a port in use or malformed JSON settings, get a fixed description. Exception messages are not written there, because they can contain configuration values. See [Start-up and shutdown](deployment.md#start-up-and-shutdown).

## Errors

Error responses use [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457) Problem Details. `AddProblemDetails` provides the format for the exception handler, status code pages and validation results. Validation errors are always Problem Details. For `404`, `405` and `500`, ASP.NET Core writes Problem Details only when the client's `Accept` header allows JSON; otherwise the body is plain text (`404`, `405`) or empty (`500`). Each Problem Details response includes a `traceId` that matches the `traceresponse` header. No exception messages or stack traces are returned in any environment.

## Logging and correlation

The app uses the built-in .NET console logger. Production writes JSON, one object per line, with UTC timestamps. Development uses the readable `simple` format.

Request logs include the path but never the query string, headers or bodies. This keeps personalised names and credentials out of the logs. `Microsoft.AspNetCore` categories stay at `Warning`, because ASP.NET Core's own request logs include full URLs.

Correlation uses .NET's built-in `Activity` support, with W3C trace context IDs. The trace ID is the link between a response's `traceresponse` header, its Problem Details `traceId` and the log scopes for the request. The app forces W3C-format IDs, so it never builds an ID from other client input. It does not export traces. See [Logs and request correlation](deployment.md#logs-and-request-correlation).

## Health monitoring

Health checks use the built-in health checks middleware:

- `/health/live` runs no checks. A `200` response means that the process can serve requests. It never returns `503`: a failed liveness check shows up as no response or a timeout.
- `/health/ready` runs checks tagged `ready`. There are none yet, because the app has no dependencies.

Both return plain text with no details, and neither is request-logged. A new dependency should add a `ready` check rather than a new endpoint.

## Container runtime

The [Dockerfile](../Dockerfile) builds the app in the .NET SDK image, then copies the published output to the Ubuntu chiseled ASP.NET Core runtime image. The runtime image has no shell or package manager, and the app runs as the non-root `app` user on port 8080, in Production. Both base images are pinned by version and digest.

There is no container `HEALTHCHECK`, because the image has no tool to run one. The platform calls the health endpoints instead.

## Quality gates

| Gate | Where | What it checks |
| --- | --- | --- |
| Compiler and analysers | Build | Nullable references and .NET analysers, with warnings as errors |
| NuGet audit | Restore, including `docker build` | Known vulnerabilities in direct and transitive packages |
| Formatting | CI (Linux) | `.editorconfig` rules |
| Integration tests | CI (Linux and Windows) | API behaviour, errors, configuration, health checks, logging and correlation |
| Coverage | CI (Linux) | Reported for information. There is no threshold |
| Container smoke test | CI | The built image: user, Production behaviour, logs, shutdown and start-up failure |
| Image scan and SBOM | CI | Vulnerabilities in the image's OS packages and .NET components |

The three CI jobs are required checks on `main`. See [Development](development.md) to run them locally.

## Design decisions

- **Minimal APIs, without extra layers.** There are two application endpoints and no business logic beyond validation. Controllers, services, repositories, MediatR or CQRS would add indirection without separating any real concerns. Add a layer when a real need appears, for example a second consumer of the same logic.
- **Built-in platform features first.** Logging, health checks, Problem Details, OpenAPI and trace context all come from .NET and ASP.NET Core. The only extra runtime package is Swagger UI, which is used in Development only.
- **Integration tests rather than unit tests.** Most of the behaviour is in the ASP.NET Core pipeline, so the tests send real HTTP requests to the in-memory app.
- **Chiseled runtime image.** It is smaller and has fewer packages to patch. The cost is that the image has no shell for debugging or health check commands.
- **No HTTPS in the container.** TLS belongs to the platform in front of it, which manages certificates.
- **No authentication, CORS or rate limiting.** There is nothing to protect yet. Each would need a real requirement to design it correctly.
