# API reference

This page describes the behaviour of the HelloApi endpoints, error responses and configuration. To run the API, see [Getting started](getting-started.md).

## Endpoints

### `GET /`

Returns basic information about the API. It always returns the same response while the application is running, so it is not a health probe.

```json
{
  "status": "ok",
  "app": "HelloApi",
  "framework": ".NET"
}
```

| Status | Content type | Body |
| --- | --- | --- |
| `200 OK` | `application/json` | `StatusResponse` |

### `GET /api/hello`

Returns a greeting.

| Query parameter | Required | Description |
| --- | --- | --- |
| `name` | No | Name to greet. |

Without `name`, the endpoint returns the configured default greeting:

```json
{
  "message": "Hello from Tommy in Nairobi! 🚀 Powered by .NET 10"
}
```

With `name`, it returns a personalised greeting. For example, `GET /api/hello?name=Alex` returns:

```json
{
  "message": "Hello, Alex!"
}
```

| Status | Content type | Body |
| --- | --- | --- |
| `200 OK` | `application/json` | `GreetingResponse` |
| `400 Bad Request` | `application/problem+json` | `HttpValidationProblemDetails` |

#### Name validation

When `name` is present, the API:

1. Rejects the request if `name` appears more than once, for example `?name=Alex&name=Sam`.
2. Rejects the name if it contains a control character (Unicode category `Cc`), such as a tab, newline or null character. This check runs before trimming, so a leading or trailing newline is rejected rather than removed.
3. Rejects the name if it contains a bidirectional formatting character (`U+061C`, `U+200E`, `U+200F`, `U+202A` to `U+202E` or `U+2066` to `U+2069`). These characters can change how surrounding text is displayed.
4. Removes leading and trailing whitespace, including non-breaking and ideographic spaces.
5. Rejects the name if nothing is left. This includes `?name=` with no value.
6. Rejects the name if it is longer than 100 characters. Length is counted in Unicode scalar values, so a character outside the Basic Multilingual Plane (such as `𠀀`) counts as one character.

Any other characters are allowed, including letters from any script, spaces, apostrophes and hyphens. For example, `José`, `O'Brien`, `Mary-Jane`, `Nguyễn Văn An` and `李小龍` are all valid.

The name is returned as JSON text, so the API does not HTML-encode it. Clients that display it in HTML must encode it themselves.

#### Unicode in responses

The default JSON serialiser escapes non-ASCII characters. On the wire, the rocket emoji in the default greeting is sent as `\uD83D\uDE80`. JSON parsers decode this to the original character, so clients should compare decoded values rather than raw response text.

### `GET /health/live` and `GET /health/ready`

Health checks for container platforms and load balancers. Both are available in every environment.

| Endpoint | Status | Content type | Body |
| --- | --- | --- | --- |
| `/health/live` | `200 OK` | `text/plain` | `Healthy` |
| `/health/ready` | `200 OK` or `503 Service Unavailable` | `text/plain` | `Healthy`, `Degraded` or `Unhealthy` |

Liveness runs no checks, so it returns `200 Healthy` whenever the app can respond. It never returns `503`; if the app is not alive, the request gets no response or times out. Readiness runs every check tagged `ready`; the app has none yet, so it currently returns the same result as liveness. Responses include `Cache-Control: no-store, no-cache` and never include check details. See [Health monitoring](deployment.md#health-monitoring) for how to use them.

## Response headers

Every response, including errors, has a `traceresponse` header that identifies the request:

```text
traceresponse: 00-f799f47641bdb6b644efa7c80d516d7e-57cf834e54f10b3e-00
```

The value uses the format of the [W3C Trace Context](https://www.w3.org/TR/trace-context/) `traceparent` header: `00-{trace ID}-{span ID}-{flags}`.

- **Trace ID:** the caller's trace ID if the request has a `traceparent` header that .NET accepts, otherwise a new random ID. .NET accepts version `00`, and a later version such as `01` with exactly the four version `00` fields.
- **Span ID:** a new ID for this request in the app.
- **Flags:** copied from the caller's `traceparent`, otherwise `00`. The app does not sample or record traces itself.

The same value appears as `traceId` in Problem Details responses, and the trace ID appears in the app's logs for the request. The app never builds the value from other client input. A `traceparent` with version `ff`, extra fields, invalid flags or an all-zero parent ID, the legacy `Request-Id` header and headers such as `X-Correlation-Id` start a new trace and are not echoed. See [Logs and request correlation](deployment.md#logs-and-request-correlation).

The header name is a convention, not a standard. The W3C Trace Context editor's drafts once defined a `traceresponse` header, but it was removed from Level 2 and is not part of the Level 1 Recommendation or any later published version. Clients should treat it as specific to this API.

## Error responses

Errors use [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457) Problem Details with the `application/problem+json` content type. Validation errors always do. For the other errors, ASP.NET Core uses Problem Details only when the client's `Accept` header allows JSON, for example when it is missing, `*/*` or `application/json`. Otherwise a `404` or `405` has a short `text/plain` body and a `500` has an empty body.

| Situation | Status | Notes |
| --- | --- | --- |
| Invalid `name` | `400` | `errors` lists messages for `name`. |
| Unknown route | `404` | |
| Unsupported HTTP method | `405` | The `Allow` header lists the supported methods. |
| Unhandled exception | `500` | No exception message or stack trace is included. |

Every Problem Details response has a `traceId` field. It has the same value as the response's `traceresponse` header.

Example validation response:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": {
    "name": ["Name must not be empty or whitespace."]
  },
  "traceId": "00-90d18b12079dc1891fcb44bdcb892754-af2d3e8408980fb8-00"
}
```

## Configuration

The default greeting is bound from the `Greeting` configuration section into `GreetingOptions`.

| Setting | Environment variable | Default |
| --- | --- | --- |
| `Greeting:DefaultMessage` | `Greeting__DefaultMessage` | `Hello from Tommy in Nairobi! 🚀 Powered by .NET 10` |

Any standard ASP.NET Core configuration provider can set it, including `appsettings.json`, environment variables and command-line arguments. For example:

```json
{
  "Greeting": {
    "DefaultMessage": "G'day from Sydney"
  }
}
```

The settings are validated when the application starts. `DefaultMessage` must not be empty or whitespace and must be 200 characters or fewer, counted in UTF-16 code units, so an emoji counts as two. If validation fails, the application logs the `OptionsValidationException`, writes a diagnostic to standard error and exits with code `1` instead of serving incorrect responses.

## OpenAPI and Swagger UI

In the Development environment:

- The OpenAPI 3.1 document is served at `/openapi/v1.json` by `Microsoft.AspNetCore.OpenApi`.
- Swagger UI is served at `/swagger`, using `Swashbuckle.AspNetCore.SwaggerUI` only.

In all other environments, both routes return `404 Not Found`.

The document includes operation IDs (`GetStatus` and `GetGreeting`), tags, summaries, the `name` query parameter and response schemas for each status code.
