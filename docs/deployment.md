# Deployment

This guide describes how the HelloApi container behaves and what it expects from the environment it runs in. To build and run the container for the first time, see [Getting started](getting-started.md).

## Deployment assumptions

HelloApi is a single stateless service. It is designed to run:

- As a container, one or more instances, with no shared state between them.
- Behind a reverse proxy, load balancer or hosting platform that terminates TLS and forwards plain HTTP to the container on port 8080.
- With health checks and log collection provided by the platform.

It has no database, cache, authentication, CORS policy or rate limiting. Add them only when a real requirement appears, and add a readiness check for any new dependency.

## Container image

The [Dockerfile](../Dockerfile) has two stages:

| Stage | Base image | Purpose |
| --- | --- | --- |
| `build` | `mcr.microsoft.com/dotnet/sdk:10.0.405-noble` | Restores and publishes the app in Release |
| `final` | `mcr.microsoft.com/dotnet/aspnet:10.0.16-noble-chiseled` | Runs the published app |

The runtime image is an [Ubuntu chiseled](https://learn.microsoft.com/dotnet/core/docker/container-images#scenario-based-images) image. It contains only the .NET runtime, ASP.NET Core and the libraries they need. It has no shell, package manager, `curl` or `wget`. The final image contains the published app only, with no SDK or source code.

The chiseled image does not include ICU, so the runtime uses invariant globalisation (`DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true`). The app does not use culture-specific formatting, and the container smoke tests include an international name.

### Build security

The build stage copies `Directory.Build.props`, so the image build uses the same rules as CI:

- NuGet audit checks direct and transitive packages.
- Warnings are treated as errors, so a package with a known vulnerability fails `docker build`.

The [`.dockerignore`](../.dockerignore) file allows only the build settings and `src/HelloApi` into the build context. Git metadata, tests, documentation and local build output are excluded. The image contains no credentials or secrets.

### Image updates

Both base images are pinned to an exact .NET version and an image digest, so a build always uses the same images. [Dependabot](../.github/dependabot.yml) checks the Dockerfile weekly:

- It proposes new .NET 10 patch versions of both images together.
- It proposes a new digest when Microsoft rebuilds an image for operating system security fixes.
- It ignores new .NET major versions, because those are planned upgrades.

Each update runs the full CI workflow, including the container smoke test and image scan, before it can be merged.

### Vulnerability scanning and SBOM

CI scans the final runtime image with [Trivy](https://trivy.dev/) after the smoke test, using [`tests/container/scan-image.sh`](../tests/container/scan-image.sh). Trivy reads the image's Ubuntu package records and the .NET `deps.json` files, so the scan covers operating system packages, the .NET and ASP.NET Core runtimes, and the app's NuGet packages.

| Finding | Result |
| --- | --- |
| High or Critical, fix available | The job fails |
| High or Critical, no fix available | Reported, the job passes |
| Medium, Low or Unknown | Reported, the job passes |
| Scanner error, database download failure, or incomplete or inconsistent report | The job fails, with a separate message |

No findings are ignored. The job also writes a [CycloneDX](https://cyclonedx.org/) software bill of materials (SBOM). The SBOM and the full findings are uploaded as the `container-reports` artifact, kept for 14 days, and summarised on the run's summary page. See [Container scanning](development.md#container-scanning) to run the scan locally.

A passing scan means that, at the time of the scan, Trivy's database had no High or Critical advisory with an available fix for the image. Medium, Low and Unknown findings are allowed, even when a fix exists, and High or Critical findings without a fix are allowed too. It does not prove that the image has no vulnerabilities. New advisories can make a later scan fail without any change to the repository. The fix is then normally a base image update.

## Runtime behaviour

| Setting | Value | Set by |
| --- | --- | --- |
| Environment | `Production` | ASP.NET Core default when `ASPNETCORE_ENVIRONMENT` is not set |
| HTTP port | `8080` | `ASPNETCORE_HTTP_PORTS` in the base image |
| User | `app` (UID 1654) | `USER $APP_UID` in the Dockerfile |
| Working directory | `/app` | Dockerfile |
| Entry point | `dotnet HelloApi.dll` | Dockerfile |

In Production:

- Swagger UI (`/swagger`) and the OpenAPI document (`/openapi/v1.json`) return `404`.
- Error responses never include exception messages or stack traces. They are Problem Details when the client accepts JSON; see [Error responses](api-reference.md#error-responses).
- Logs are JSON, one object per line.

### Non-root and least privilege

The app runs as the non-root `app` user and never needs root. It writes nothing to disk, so the container runs with a read-only file system. The [smoke test](../tests/container/smoke-test.sh) runs it with these restrictions:

```bash
docker run --read-only --cap-drop ALL --security-opt no-new-privileges --publish 8080:8080 hello-api
```

### Start-up and shutdown

`dotnet` runs as the container's main process and receives `SIGTERM` from `docker stop` or the platform. The app finishes in-flight requests, logs `Application is shutting down...` and exits with code `0`.

If the host cannot be created, for example because `appsettings.json` is not valid JSON, the app exits with code `1` before logging is set up. The only output is a diagnostic on standard error:

```text
HelloApi could not start: the host could not be created.
  Cause: a JSON configuration file, such as appsettings.json, is not valid JSON.
  Exception types: System.IO.InvalidDataException -> System.FormatException -> System.Text.Json.JsonReaderException
```

If the host is created but cannot start, for example because `Greeting__DefaultMessage` is empty or the port is in use, the host logs `Hosting failed to start` at `Error` level with the exception, as JSON. The app also writes a diagnostic to standard error, such as `HelloApi stopped: the host failed to start or run.` with `Cause: the HTTP port is already in use.`, so the cause is visible even if `Error` logs are filtered out. It then exits with code `1`.

The diagnostic describes known causes (invalid options, a port in use and malformed JSON settings) with fixed text. For any other failure it says the cause is not recognised and lists only the exception types. It never includes exception messages, because they can contain configuration values: an unsupported log level, for example, is quoted in its exception message. This applies only to the standard error diagnostic. The JSON `Hosting failed to start` log comes from the framework and includes the exception message, so do not assume that logs never contain configuration values.

These cases were verified with the published app and in the container as process 1. An exception that escapes the host while it is running is handled by the same code. Platforms should treat any non-zero exit as a failed start, because the runtime itself can still end the process with another code, for example after a native crash or when killed.

Before this was handled, the start-up exception was unhandled and the .NET runtime aborted the process. This was verified: it ended with `SIGABRT` (exit code `134`) outside a container, and with exit code `139` as process 1 in a container. The likely reason for `139` is that Linux does not deliver a default-action signal that process 1 sends to itself, so glibc's `abort()` falls back to a further fault; this explanation was not traced in detail. A crash during normal operation could still end this way. Running the container with `--init` makes such exit codes match the usual signal numbers.

## Configuration

Every setting can be supplied through standard ASP.NET Core configuration. Use environment variables in containers, with `__` (two underscores) between section names.

| Environment variable | Default | Purpose |
| --- | --- | --- |
| `Greeting__DefaultMessage` | `Hello from Tommy in Nairobi! 🚀 Powered by .NET 10` | Default greeting. Must not be empty or whitespace, and at most 200 characters. |
| `ASPNETCORE_ENVIRONMENT` | `Production` | Hosting environment. Do not use `Development` for public deployments. |
| `ASPNETCORE_HTTP_PORTS` | `8080` | Port the app listens on inside the container. |
| `Logging__LogLevel__Default` | `Information` | Minimum log level for app and start-up logs. |
| `Logging__LogLevel__Microsoft.AspNetCore.HttpLogging` | `Information` | Request log level. Set to `Warning` to turn the request log off. |
| `Logging__Console__FormatterName` | `json` | Console log format: `json`, or `simple` for readable text. |

For example:

```bash
docker run --rm --publish 8080:8080 \
  --env "Greeting__DefaultMessage=G'day from Docker" \
  --env Logging__LogLevel__Default=Warning \
  hello-api
```

`AllowedHosts` is `*`, so the app accepts any `Host` header. If the app is exposed without a proxy that checks host names, set `AllowedHosts` to the expected host names, for example `AllowedHosts=api.example.com`.

## TLS and forwarded headers

The container serves plain HTTP only. Public deployments should terminate TLS at a reverse proxy, load balancer or hosting platform, and forward requests to port 8080 over a private network.

The app does not process `X-Forwarded-*` headers, because it does not generate absolute URLs, redirect to HTTPS or make decisions based on the client IP address. Add the ASP.NET Core forwarded headers middleware if a future feature needs the original scheme, host or client address.

## Health monitoring

| Endpoint | Meaning | Healthy | Unhealthy |
| --- | --- | --- | --- |
| `GET /health/live` | The process is running and can handle requests. Runs no checks. | `200 Healthy` | No response or a timeout; never `503` |
| `GET /health/ready` | The app is ready for traffic. Runs every check tagged `ready`. | `200 Healthy` | `503 Unhealthy` |

The app has no external dependencies yet, so it has no readiness checks and both endpoints return the same result. Readiness becomes different when a dependency, such as a database, is added with a health check tagged `ready`. The platform should then stop sending traffic to an instance that is not ready, but should only restart an instance that fails liveness.

Health responses are plain text (`Healthy`, `Degraded` or `Unhealthy`) and never include check names, descriptions or exception details. They are not cached and are not written to the request log, so frequent probes do not fill the logs.

### Container health checks

The Dockerfile has no `HEALTHCHECK` instruction. A `HEALTHCHECK` runs inside the container, and the chiseled image has no shell, `curl` or `wget` to call the endpoint. Adding a probing tool would increase the image size and attack surface. Use the platform's HTTP health probes instead, pointing at `/health/live` and `/health/ready` on port 8080.

To check a running container from the host:

```bash
curl --fail http://localhost:8080/health/ready
```

## Logs and request correlation

The app writes logs to standard output, where the container platform collects them. In Production each line is a JSON object with a UTC timestamp, level, category, message, structured values and scopes.

The app logs:

- **Start-up and shutdown:** the listening address, environment and shutdown.
- **Requests:** one `Information` entry per request, with the method, path, status code and duration in milliseconds. Health probes are excluded.
- **Errors:** unhandled exceptions at `Error` level, with the exception.

Every request log and error entry has scopes with `TraceId`, `SpanId`, `ParentId`, `ConnectionId`, `RequestId` and `RequestPath`. `ParentId` is the caller's span ID from `traceparent`, or zeros when there is none.

The request log never includes query strings, request or response bodies, or headers. Personalised names are passed in the query string, so they are not logged.

ASP.NET Core's own request logs (`Microsoft.AspNetCore.Hosting.Diagnostics`) include the full URL, query string included. `appsettings.json` keeps `Microsoft.AspNetCore` categories at `Warning` to prevent this. Avoid lowering that level in Production. Always run the app from its publish folder, as the container does, so that `appsettings.json` is loaded.

### Trace IDs

Each response has a `traceresponse` header with the request's trace context ID, in the W3C `traceparent` format. The header name is not a W3C standard; see [Response headers](api-reference.md#response-headers).

```text
traceresponse: 00-f799f47641bdb6b644efa7c80d516d7e-57cf834e54f10b3e-00
```

The second part is the trace ID. It matches:

- The `TraceId` value in the log scopes for that request.
- The `traceId` field in Problem Details responses, which has the same full value as the header.

To find the logs for a failed request, take the trace ID from the response and search the logs for it.

If a request has a W3C `traceparent` header that .NET can parse, for example from a proxy or another service, the app continues that trace and uses its trace ID. That includes version `00` and a later version, such as `01`, in the same four-field form. Other values, such as version `ff`, extra fields, invalid flags or an all-zero parent ID, start a new trace, as do the legacy `Request-Id` header and headers such as `X-Correlation-Id` or `X-Request-Id`. Their values are never echoed back or logged.

The app forces W3C-format IDs (`Activity.ForceDefaultIdFormat`). Without this, .NET would use its older hierarchical ID format for some incoming headers, and that format includes the client's value.

The app does not export traces to a tracing system. The IDs are for correlating responses and logs.

## Limitations

- No HTTPS inside the container. TLS must be terminated in front of it.
- No container `HEALTHCHECK`. Use platform health probes.
- No trace or metrics export, and no external monitoring.
- No published container image. Build the image from source. Images are not signed and have no registry attestations.
- Images are built and tested for `linux/amd64` only.
- Readiness and liveness are identical until the app has a dependency to check.
