# Getting started

This guide shows how to run HelloApi on your machine, with the .NET SDK or with Docker, and how to try it out.

## Prerequisites

You need one of these:

- The [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), version 10.0.405 or a later 10.0 release. If `dotnet` is not found after installing, see [SDK not on `PATH`](development.md#sdk-not-on-path).
- [Docker](https://docs.docker.com/get-started/get-docker/). You do not need the .NET SDK to build and run the container.

You also need Git to clone the repository. The examples use `curl`, but a browser works for every `GET` request.

```bash
git clone https://github.com/sirelvice/dotnet-hello-api.git
cd dotnet-hello-api
```

## Run with the .NET SDK

```bash
dotnet run --project src/HelloApi
```

The API runs in the Development environment at `http://localhost:5136`. Logs use a readable text format.

Development also serves:

- Swagger UI: <http://localhost:5136/swagger>
- The OpenAPI document: <http://localhost:5136/openapi/v1.json>

Press `Ctrl+C` to stop the API.

## Run with Docker

Build the image from the repository root, then start a container:

```bash
docker build --tag hello-api .
docker run --rm --detach --publish 8080:8080 --name hello-api hello-api
```

The container listens on port 8080 and runs in the Production environment. Logs are JSON, and Swagger UI and the OpenAPI document are not available.

If port 8080 is already in use on your machine, publish a different host port, such as `--publish 8081:8080`, and use that port in the examples.

To see the logs, and to stop and remove the container:

```bash
docker logs hello-api
docker stop hello-api
```

## Try the API

The examples use port 8080 (Docker). Use port 5136 if you started the API with `dotnet run`.

```bash
curl http://localhost:8080/
# {"status":"ok","app":"HelloApi","framework":".NET"}

curl http://localhost:8080/api/hello
# {"message":"Hello from Tommy in Nairobi! \uD83D\uDE80 Powered by .NET 10"}

curl "http://localhost:8080/api/hello?name=Alex"
# {"message":"Hello, Alex!"}
```

The raw JSON escapes the emoji in the default greeting as `\uD83D\uDE80`. Browsers and JSON parsers show it as 🚀.

An invalid name returns `400 Bad Request` with Problem Details:

```bash
curl -i "http://localhost:8080/api/hello?name=%20"
# HTTP/1.1 400 Bad Request
# Content-Type: application/problem+json
# traceresponse: 00-f799f47641bdb6b644efa7c80d516d7e-57cf834e54f10b3e-00
# {"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"One or more validation errors occurred.","status":400,"errors":{"name":["Name must not be empty or whitespace."]},"traceId":"00-f799f47641bdb6b644efa7c80d516d7e-57cf834e54f10b3e-00"}
```

The [API reference](api-reference.md) lists the validation rules and error responses.

## Check health

```bash
curl http://localhost:8080/health/live
# Healthy

curl http://localhost:8080/health/ready
# Healthy
```

Both return `200 OK` when healthy and `503 Service Unavailable` when unhealthy. See [Health monitoring](deployment.md#health-monitoring) for the difference between them.

## Change the default greeting

Set `Greeting__DefaultMessage` as an environment variable.

With the .NET SDK on Linux or macOS:

```bash
Greeting__DefaultMessage="G'day from Sydney" dotnet run --project src/HelloApi
```

With Docker:

```bash
docker run --rm --detach --publish 8080:8080 --name hello-api \
  --env "Greeting__DefaultMessage=G'day from Docker" hello-api
```

Then `curl http://localhost:8080/api/hello` returns the new message. An empty or whitespace-only value stops the app at start-up with a validation error.

## Next steps

- [API reference](api-reference.md): every endpoint, header and error response
- [Deployment](deployment.md): running the container in a production-style environment
- [Architecture](architecture.md): how the app is structured, and why
- [Development](development.md): building, testing and checking changes
