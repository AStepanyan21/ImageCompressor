<div align="center">

# ◧ ImageCompressor

**Make images and videos lighter and convert images between formats.**

A full-stack web app for compressing and converting JPEG, PNG, WebP, AVIF, HEIC, GIF, BMP and TIFF images, and for compressing videos to MP4. Uploads are processed in the background by a RabbitMQ-driven worker, and the page updates live over SignalR. Compression and conversion are two separate tools, each with its own page and history: compression keeps the format and lets you pick the quality, conversion changes the format. Videos have a page of their own with quality presets and live progress. You compare the original with the result using a before/after slider, and both the original and the result are saved to your account.

[![CI](https://github.com/AStepanyan21/ImageCompressor/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/AStepanyan21/ImageCompressor/actions/workflows/ci.yml)
![.NET 9](https://img.shields.io/badge/.NET-9-512BD4?logo=dotnet&logoColor=white)
![React 19](https://img.shields.io/badge/React-19-61DAFB?logo=react&logoColor=black)
![Vite](https://img.shields.io/badge/Vite-8-646CFF?logo=vite&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-17-4169E1?logo=postgresql&logoColor=white)
![Redis](https://img.shields.io/badge/Redis-sessions-DC382D?logo=redis&logoColor=white)
![MinIO](https://img.shields.io/badge/MinIO-S3_storage-C72E49?logo=minio&logoColor=white)
![RabbitMQ](https://img.shields.io/badge/RabbitMQ-MassTransit-FF6600?logo=rabbitmq&logoColor=white)

<img src="docs/screenshots/compare.png" alt="Before/after comparison slider showing the original image on the left and the compressed one on the right" width="820">

</div>

---

## Contents

- [Features](#features)
- [Screenshots](#screenshots)
- [Tech stack](#tech-stack)
- [Architecture](#architecture)
- [Getting started](#getting-started)
- [Configuration](#configuration)
- [API reference](#api-reference)
- [How compression works](#how-compression-works)
- [Testing](#testing)
- [Project structure](#project-structure)
- [Security notes](#security-notes)
- [Roadmap](#roadmap)

## Features

- 🗜️ **Compression** (`/compress`): a JPEG stays a JPEG and a PNG stays a PNG, and the result is never larger than the original. HEIC/HEIF photos (e.g. from iPhone) become JPEG.
- 🔄 **Conversion** (`/convert`) to JPEG, PNG, WebP, AVIF, GIF, BMP or TIFF. Lossy targets (JPEG, WebP, AVIF) take a quality (default 90); PNG, GIF, BMP and TIFF are converted without quality loss.
- 🎬 **Video compression** (`/video`): MP4, MOV, MKV and WebM up to 4 GB, 60 minutes and 4K become MP4 (H.264) with one of three presets and an optional 1080p/720p limit. Shows live progress, can be cancelled, and the result plays right on the page with seeking.
- ⚙️ **Background processing**: the API stores the original and queues a job in RabbitMQ; a MassTransit consumer compresses or converts it. It runs inside the API or as a separate worker process.
- ⚡ **Live status** over SignalR: queued → processing → done/failed, with polling as a fallback.
- 🎚️ **Adjustable quality** from 1 to 100 using a slider (default 75 for compression, 90 for lossy conversion).
- ↔️ **Before/after slider**: drag the divider with a mouse, a finger or the keyboard to compare the original with the result. Zoom in up to 800% (buttons, double-click, pinch, Ctrl + scroll or `+`/`-` keys) and move the image to inspect details.
- 🖼️ **Separate compression and conversion histories** with thumbnails, status, sizes (and formats for conversions), savings and quality. Originals are kept and can be downloaded. Entries can be deleted together with their files. A full-screen viewer supports arrow-key navigation.
- 📥 **Downloads** use the original file name (with a `-compressed` suffix for compressed images).
- 🔐 **Accounts**: sign-up and login with an HttpOnly JWT cookie and server-side sessions in Redis.
- 🔒 **Private storage**: images are streamed through the API with per-user access checks, so the bucket is never public.
- 🌍 **English and Russian UI**, switchable at runtime. The choice is remembered.
- 🌗 **Light and dark themes** follow the system setting. The layout is responsive down to phone screens.
- 📦 **Large files**: uploads up to **4 GB** are streamed to disk and S3, never held in memory, with a progress bar in the browser. Images are limited to 100 megapixels.

## Screenshots

| Upload & history | Full-screen viewer |
| :---: | :---: |
| <img src="docs/screenshots/history.png" alt="Upload form with quality slider, compression history and the open profile menu" width="420"> | <img src="docs/screenshots/viewer.png" alt="Full-screen image viewer opened from the history" width="420"> |
| **Conversion** | **Video** |
| <img src="docs/screenshots/convert.png" alt="PNG image converted to WebP with a before/after slider" width="420"> | <img src="docs/screenshots/video.png" alt="Compressed video in the player with its size, resolution and duration" width="420"> |
| **Login** | **Mobile (Russian UI)** |
| <img src="docs/screenshots/login.png" alt="Login form" width="420"> | <img src="docs/screenshots/mobile.png" alt="Compression result on a phone with the Russian interface" width="200"> |

## Tech stack

| Layer | Technologies |
| --- | --- |
| **Frontend** | React 19, TypeScript, React Router 7, Vite 8, Vitest + Testing Library, oxlint |
| **Backend** | ASP.NET Core (.NET 9), JWT bearer auth (read from a cookie), Swagger |
| **Image processing** | [Magick.NET](https://github.com/dlemstra/Magick.NET) (ImageMagick, Apache 2.0) for every format, including HEIC and AVIF |
| **Video processing** | [FFmpeg](https://ffmpeg.org/) as a separate process (H.264 with x264, AAC) |
| **Messaging** | RabbitMQ 4 + [MassTransit](https://masstransit.io/) 8 (Apache-2.0), SignalR for browser notifications |
| **Data** | PostgreSQL 17 + EF Core 9 (Npgsql) |
| **Sessions** | Redis (`IDistributedCache`) |
| **Storage** | MinIO / any S3-compatible storage (AWS SDK for .NET) |
| **Tests** | xUnit + Moq, WebApplicationFactory + Testcontainers on the backend, Vitest + jsdom on the frontend |

## Architecture

```mermaid
flowchart LR
    subgraph Browser
        SPA["React SPA<br/>(Vite)"]
    end

    subgraph API["ASP.NET Core API"]
        Auth["AuthController<br/>/api/auth/*"]
        Img["ImageController<br/>/api/image/*"]
        Hub["ProcessingHub<br/>/hubs/images"]
        StatusC["ImageStatusChangedConsumer"]
    end

    subgraph Worker["Processing consumer<br/>(in the API or ImageCompressor.Worker)"]
        StartC["Start step<br/>(outbox)"]
        CompC["ProcessImageConsumer<br/>(heavy work)"]
        FinishC["Finish step<br/>(outbox)"]
        Comp["ImageCompressionService<br/>(Magick.NET)"]
    end

    PG[("PostgreSQL<br/>users, image records")]
    RD[("Redis<br/>sessions")]
    S3[("MinIO / S3<br/>originals + results")]
    MQ[["RabbitMQ"]]

    SPA -- "same-origin /api<br/>HttpOnly cookie" --> Auth
    SPA --> Img
    SPA <-. "WebSocket" .-> Hub
    Auth --> PG
    Auth --> RD
    Img --> PG
    Img --> S3
    Img -- "ProcessImage<br/>(outbox)" --> MQ
    MQ --> StartC
    StartC --> PG
    StartC -- "RunImageProcessing" --> MQ
    MQ --> CompC
    CompC --> Comp
    CompC --> S3
    CompC -- "ImageProcessed" --> MQ
    MQ --> FinishC
    FinishC --> PG
    StartC -- "ImageStatusChanged" --> MQ
    FinishC -- "ImageStatusChanged" --> MQ
    MQ --> StatusC
    StatusC --> Hub
```

**An upload, step by step:**

1. The SPA sends the file and the quality to `POST /api/image/compress`, or the file, the target format and (for lossy formats) the quality to `POST /api/image/convert`.
2. The API checks the session cookie (the JWT carries a session id, the session lives in Redis) and reads only the image header to reject non-images and images over 100 MP right away.
3. The original is streamed to S3 under `originals/{userId}/{guid}.{ext}`, a `Pending` record with its operation (`Compress` or `Convert`) and a `ProcessImage` command are saved in **one transaction** (transactional outbox), and the API answers **202 Accepted**. The command reaches the `process-image` queue right after, or as soon as RabbitMQ is back.
4. The start step marks the image `Processing` and queues the heavy work.
5. The worker downloads the original to a temp file, applies EXIF orientation, strips metadata, compresses or converts it and uploads the result to `compressed/` or `converted/{userId}/{guid}.{ext}`. This step can take minutes, so it runs outside any database transaction.
6. The finish step marks the record `Completed` (or `Failed` with a reason).
7. The start and finish steps publish `ImageStatusChanged` in the same transaction as the status change, so the browser never misses an update. Every API instance receives it and pushes the updated image to the owner's browser through SignalR.

The SPA always calls the API with **relative** `/api/...` URLs. In development Vite proxies them to the API. In production the API serves the built SPA from `wwwroot`. Because the SPA and the API share one origin, the `SameSite=Strict` auth cookie works without any CORS setup.

## Getting started

### Prerequisites

- [.NET SDK 9](https://dotnet.microsoft.com/download)
- [Node.js](https://nodejs.org/) 20.19+ or 22.12+ and npm
- [Docker](https://www.docker.com/) with Docker Compose
- [FFmpeg](https://ffmpeg.org/) for video compression (`brew install ffmpeg`, `apt install ffmpeg`); everything else works without it
- The EF Core CLI:

```bash
dotnet tool install --global dotnet-ef
```

### Quick start (one command)

[`ImageCompressor/scripts/dev.sh`](ImageCompressor/scripts/dev.sh) does all the steps below. It starts the containers, initializes MinIO, applies migrations, builds the solution and runs the API and the Vite dev server:

```bash
ImageCompressor/scripts/dev.sh            # API (with the compression consumer) + UI
ImageCompressor/scripts/dev.sh --worker   # compression in a separate Worker process
ImageCompressor/scripts/dev.sh stop       # stop the Docker containers (data is kept)
```

Other options: `--skip-migrations`, `--no-client`, `--help`. Output of each app is prefixed (`[api]`, `[worker]`, `[client]`) and also written to `.dev-logs/`. Press Ctrl+C to stop the apps; the containers keep running.

The manual steps follow.

### 1. Start the infrastructure

PostgreSQL, Redis, MinIO and RabbitMQ are defined in [`ImageCompressor/docker-compose.yml`](ImageCompressor/docker-compose.yml):

```bash
docker compose -f ImageCompressor/docker-compose.yml up -d
```

### 2. Initialize MinIO

The script waits for MinIO to become ready, creates the bucket and keeps it private. It is idempotent, so you can run it again at any time:

```bash
ImageCompressor/scripts/minio-init.sh
```

### 3. Apply database migrations

```bash
dotnet ef database update --project ImageCompressor.EntityFramework --startup-project ImageCompressor
```

### 4. Run the API

```bash
dotnet run --project ImageCompressor/ImageCompressor.csproj
```

The API listens on `http://localhost:5114`. Swagger UI is available at `http://localhost:5114/swagger` in Development.

By default the API also runs the compression consumer (`Worker:Enabled = true`), so nothing else is needed locally. To process images in a separate process instead, set `Worker__Enabled=false` for the API and start the worker:

```bash
dotnet run --project ImageCompressor.Worker/ImageCompressor.Worker.csproj
```

Several API instances and workers can run at once: workers compete for jobs in the queue, and every API instance receives status events for its own SignalR connections.

### 5. Run the frontend

```bash
cd ClientApp && npm install && npm run dev
```

Open **http://localhost:5173**, create an account and compress your first image. 🎉

### Production build

```bash
cd ClientApp && npm run build
```

This builds the SPA into `ImageCompressor/wwwroot`. The API then serves it together with `/api` from a single origin.

### Run everything in Docker

No .NET SDK or Node.js needed, only Docker. One [Dockerfile](ImageCompressor/Dockerfile) builds three images: `api` (the API with the built SPA), `worker` (image processing) and `migrator` (an EF Core migrations bundle).

```bash
cp ImageCompressor/.env.example ImageCompressor/.env
```

Set `AUTH_SIGNING_KEY` in `ImageCompressor/.env` to a random string of at least 32 characters (for example the output of `openssl rand -base64 32`), then:

```bash
docker compose -f ImageCompressor/docker-compose.yml -f ImageCompressor/docker-compose.app.yml up -d --build
```

Open **http://localhost:8080**. On start, `migrator` applies the migrations and `minio-init` creates the bucket; both run once and exit, then the `api` and the `worker` start. Processing runs only in the worker (scale it with `--scale worker=3`). The infrastructure services and their data volumes are the same as in local development, so stop the dev API (port 5114 is not used here) or the containers, not both setups at once.

To stop:

```bash
docker compose -f ImageCompressor/docker-compose.yml -f ImageCompressor/docker-compose.app.yml down
```

Other settings (port, cookie `Secure` flag behind HTTPS, worker concurrency, credentials) are listed in [`.env.example`](ImageCompressor/.env.example).

## Configuration

Development settings live in [`ImageCompressor/appsettings.Development.json`](ImageCompressor/appsettings.Development.json).

| Section | Key | Description |
| --- | --- | --- |
| `ConnectionStrings` | `ImageCompressorDb` | PostgreSQL connection string |
| `Redis` | `Configuration`, `Password` | Redis endpoint and password |
| `AuthOptions` | `Lifetime` | Session, JWT and cookie lifetime, **in minutes** |
| | `SigningKey` | JWT signing key. **Replace it outside development.** |
| | `CookieKeyName` | Auth cookie name (default `access_token`) |
| | `HttpOnly`, `Secure` | Cookie flags (both `true` by default; development sets `Secure: false` for http) |
| `AwsOptions` | `AccessKey`, `SecretKey` | S3 / MinIO credentials |
| | `BucketName` | Bucket name; must match `MINIO_BUCKET` used by the init script |
| | `Region`, `ServiceURL` | S3 region and endpoint (e.g. `http://localhost:9000` for MinIO) |
| `RabbitMq` | `Host`, `Port`, `VirtualHost`, `Username`, `Password` | RabbitMQ connection (API and worker) |
| `Worker` | `Enabled` | Run the compression consumer inside the API (default `true`) |
| | `ConcurrentMessageLimit` | Images compressed in parallel per process (default `2`; each 100 MP image needs ~400 MB RAM) |
| | `VideoConcurrentMessageLimit` | Videos compressed in parallel per process (default `1`: one FFmpeg uses all CPU cores) |
| | `TempDirectory` | Where originals/results are buffered during processing (system temp by default) |
| `Ffmpeg` | `FfmpegPath`, `FfprobePath` | Executables (found in `PATH` by default) |
| | `EncoderSpeed` | x264 preset (default `medium`): slower ones make smaller files |
| | `Threads` | Encoder threads per video (default `0`, all cores) |
| | `Timeout` | A video that takes longer fails (default 6 hours) |

The worker (`ImageCompressor.Worker/appsettings*.json`) uses the same `ConnectionStrings`, `AwsOptions`, `RabbitMq`, `Worker` and `Ffmpeg` sections.

> [!IMPORTANT]
> RabbitMQ gives a message to another worker when it is not acknowledged within `consumer_timeout`, 30 minutes by default. `docker-compose.yml` raises it to 12 hours. With your own RabbitMQ, set it above `Ffmpeg:Timeout`, or long videos will be processed again.

Environment variables used by Docker Compose and the init script:

| Variable | Default | Used by |
| --- | --- | --- |
| `MINIO_ROOT_USER` / `MINIO_ROOT_PASSWORD` | `minioadmin` | MinIO container |
| `MINIO_BUCKET` | `mybucket` | `minio-init.sh` |
| `MINIO_WAIT_TIMEOUT` | `60` | `minio-init.sh` (seconds) |
| `RABBITMQ_USER` / `RABBITMQ_PASSWORD` | `image_compressor` / `image_compressor_password` | RabbitMQ container |

> [!WARNING]
> The values committed in `appsettings.Development.json` and `docker-compose.yml` are for local development only. Never use them in production.

## API reference

All errors share one shape: `{ "message": "..." }`. Endpoints marked 🔒 require the auth cookie.

### Auth

| Method | Endpoint | Body | Response |
| --- | --- | --- | --- |
| `POST` | `/api/auth/register` | `{ username, password, confirmPassword }` | `200 { username }` and sets the cookie · `400` · `409` username taken |
| `POST` | `/api/auth/login` | `{ username, password }` | `200 { username }` and sets the cookie · `401` invalid credentials |
| `POST` | `/api/auth/logout` | none | `200`; clears the session and the cookie |
| `GET` | `/api/auth/me` 🔒 | none | `200 { username }` · `401` |

### Images

| Method | Endpoint | Description |
| --- | --- | --- |
| `POST` | `/api/image/compress` 🔒 | `multipart/form-data` with a `file` (up to 4 GB) and an optional `quality` (1–100, default `75`). Keeps the format. Returns `202` with the record in `Pending` state · `400` not an image / too many pixels · `413` too large. Works while RabbitMQ is down: processing starts when it is back. |
| `POST` | `/api/image/convert` 🔒 | `multipart/form-data` with a `file`, a required `format` (`jpeg`, `png`, `webp`, `avif`, `gif`, `bmp`, `tiff`) and an optional `quality` (JPEG/WebP/AVIF only, default `90`; other formats are lossless). Same responses as compress, plus `400` for a bad format or an image already in that format. |
| `GET` | `/api/image?operation=compress\|convert` 🔒 | Lists the current user's images of one operation (all without `operation`), newest first. |
| `GET` | `/api/image/{id}` 🔒 | One image record (status, sizes, URLs). |
| `GET` | `/api/image/{id}/content` 🔒 | Streams the result (compressed or converted) (`409` until it is ready). Add `?download=true` to download it. |
| `GET` | `/api/image/{id}/original` 🔒 | Streams the original upload (`404` for images uploaded before originals were kept). Supports `?download=true`. |
| `DELETE` | `/api/image/{id}` 🔒 | Deletes the record and both files. `204`. |

### Videos

| Method | Endpoint | Description |
| --- | --- | --- |
| `POST` | `/api/video/compress` 🔒 | `multipart/form-data` with a `file` (MP4, MOV, MKV or WebM, up to 4 GB), an optional `preset` (`high`, `balanced`, `small`; default `balanced`) and an optional `maxResolution` (`1080` or `720`, limits the shorter side). Returns `202` with the record in `Pending` state · `400` not a video · `413` too large. Damaged, too long (> 60 min) and too large (> 4K) videos become `Failed`. |
| `GET` | `/api/video` 🔒 | Lists the current user's videos, newest first. |
| `GET` | `/api/video/{id}` 🔒 | One video record (status, `progress` in percent, sizes, resolution, URLs). |
| `GET` | `/api/video/{id}/content` 🔒 | Streams the result with range requests, so players can seek (`409` until it is ready). Supports `?download=true`. |
| `GET` | `/api/video/{id}/original` 🔒 | Streams the original upload. Supports `?download=true`. |
| `DELETE` | `/api/video/{id}` 🔒 | Deletes the record and both files, and stops processing that is still running. `204`. |

### Real-time updates

`/hubs/images` (SignalR, 🔒 cookie) sends `imageUpdated` with the full image record whenever its status changes to `Processing`, `Completed` or `Failed`, and `videoUpdated` with the full video record when its status or progress changes.

<details>
<summary>Example: convert with curl</summary>

```bash
# Log in and store the cookie
curl -c cookies.txt -H 'Content-Type: application/json' \
  -d '{"username":"alice","password":"secret"}' \
  http://localhost:5114/api/auth/login

# Queue a JPEG for conversion to WebP with quality 60
curl -b cookies.txt -F file=@photo.jpg -F format=webp -F quality=60 \
  http://localhost:5114/api/image/convert

# Or compress it as JPEG with quality 60
curl -b cookies.txt -F file=@photo.jpg -F quality=60 \
  http://localhost:5114/api/image/compress

# Check its status
curl -b cookies.txt http://localhost:5114/api/image/42
```

```json
{
  "id": 42,
  "operation": "Convert",
  "originalFileName": "photo.jpg",
  "status": "Completed",
  "errorMessage": null,
  "resultContentType": "image/webp",
  "originalContentType": "image/jpeg",
  "originalSize": 1786144,
  "resultSize": 101234,
  "quality": 60,
  "targetFormat": "webp",
  "createdAt": "2026-11-30T14:06:00Z",
  "processedAt": "2026-11-30T14:06:02Z",
  "url": "/api/image/42/content",
  "downloadUrl": "/api/image/42/content?download=true",
  "originalUrl": "/api/image/42/original",
  "originalDownloadUrl": "/api/image/42/original?download=true"
}
```

</details>

## How compression works

| Format | What happens |
| --- | --- |
| **JPEG** | Re-encoded with the chosen quality |
| **WebP** | Lossy with the chosen quality; quality `100` switches to lossless |
| **PNG** | Below `100`, quantized to an optimized palette of 16–256 colors (similar to pngquant). At `100`, lossless with maximum compression. |
| **GIF** | Palette reduced to 16–256 colors depending on quality; animations keep all frames |
| **TIFF** | Re-encoded with Deflate compression |
| **AVIF** | Encoded with the chosen quality |
| **HEIC/HEIF** (input only) | Converted to JPEG when compressed, or to the chosen format |
| **BMP** | Re-encoded as is |

Other formats are rejected.

When **converting**, transparent areas are flattened onto white for JPEG and BMP, and animations keep only the first frame unless the target is GIF or WebP.

All formats are processed by ImageMagick through Magick.NET. The input format is first recognized by its signature (magic bytes) and then passed to ImageMagick explicitly, so ImageMagick never auto-detects (and parses) arbitrary formats such as SVG, MVG or PostScript.

For every format:

- **EXIF orientation is applied** to the pixels before metadata is removed, so photos never end up rotated.
- **EXIF, IPTC and XMP metadata is stripped**, including camera data and GPS. The ICC color profile is kept so colors stay correct.
- **The result is never worse than the input** when the format is kept: if re-encoding does not make the file smaller, the original bytes are kept. A conversion always produces the requested format, even if it is larger.
- **Unsupported, corrupted or oversized (> 100 MP) files** get a clear `400` error at upload time.

Here is what that looks like on real images:

| Image | Quality | Original | Compressed | Saved |
| --- | ---: | ---: | ---: | ---: |
| JPEG photo, 1600 px | 75 | 1.7 MB | 113 KB | 94 % |
| JPEG photo, 1600 px | 30 | 1.7 MB | 81 KB | 95 % |
| PNG, 800 px | 60 | 522 KB | 154 KB | 70 % |

### Video

Videos are encoded by FFmpeg to MP4: H.264 with constant quality (CRF 20, 24 or 28 depending on the preset) and stereo AAC. The rotation is applied, the metadata (including the location) is removed. If the resolution is kept and the result is not smaller, you get the original file unchanged, with its metadata. The container is recognized by its signature, and FFmpeg may read only local files. HDR videos are not converted to SDR, so their colors may look different on ordinary screens.

## Testing

```bash
dotnet test ImageCompressor.sln
```

Integration tests start PostgreSQL, Redis, MinIO and RabbitMQ in Docker with [Testcontainers](https://dotnet.testcontainers.org/), so Docker must be running (the `docker-compose.yml` services are not needed and are not touched). Without Docker, run only the unit tests:

```bash
dotnet test ImageCompressor.sln --filter "Category!=Integration"
```

```bash
cd ClientApp && npm test && npm run lint
```

The same checks run in GitHub Actions ([`.github/workflows/ci.yml`](.github/workflows/ci.yml)) on every pull request into `main`: the **Backend** job builds the solution and runs the xUnit tests, the **Frontend** job runs lint, Vitest and the production build. The **Docker** job builds the three images. A pull request is merged only when all of them are green.

- **Backend:** compression and conversion for each format (including HEIC and AVIF), metadata stripping, pixel limit, quality validation, broken and empty files, the processing consumer (compression, lossy and lossless conversion, bad input, deleted images, redelivery, retries), fault handling, response mapping, the upload size filter, password hashing and the auth service.
- **Integration (real API + containers):** registration, login, logout and session revocation, cookie flags, compression and conversion through the queue up to the finished file, validation errors, history and its filter, access to other users' images, the 409 before completion, deletion of the record and both S3 objects, SignalR updates, and the transactional outbox (an upload is accepted while RabbitMQ is down; status steps go through the consumer outbox).
- **Frontend:** the API client, login and registration forms, route guards, the compression and conversion pages with live status updates and polling, format and quality selection, separate histories, the 4 GB check, deletion, the upload progress, the before/after slider (mouse, keyboard, zoom and panning), the image viewer and language switching.

## Project structure

```text
ImageCompressor/
├── ClientApp/                         # React + Vite SPA
│   └── src/
│       ├── auth/                      # AuthContext, route guards
│       ├── components/                # ImageToolForm, ProcessingResult, ImageCompare, ImageViewer, ImageHistory, …
│       ├── i18n/                      # EN / RU translations
│       ├── pages/                     # Login, Register, ImageToolPage (/compress, /convert)
│       ├── realtime/                  # SignalR subscription hook
│       └── services/api.ts            # Typed API client
├── ImageCompressor/                   # ASP.NET Core host: controllers, services, SignalR hub, config, Docker
│   ├── Dockerfile                     # api, worker and migrator images
│   ├── docker-compose.app.yml         # the whole app on top of docker-compose.yml
│   ├── docker-compose.yml             # PostgreSQL, Redis, MinIO, RabbitMQ
│   └── scripts/                       # dev.sh (one-command local run), minio-init.sh
├── ImageCompressor.Authorization/     # JWT cookie auth, user sessions, password hashing
├── ImageCompressor.Caching/           # Redis connection and cache service
├── ImageCompressor.Core/              # Compression and conversion (Magick.NET), video compression (FFmpeg)
├── ImageCompressor.Messaging/         # MassTransit/RabbitMQ setup and message contracts
├── ImageCompressor.Processing/        # Compression consumers (hosted by the API or the worker)
├── ImageCompressor.Worker/            # Standalone host for the compression consumers
├── ImageCompressor.EntityFramework/   # DbContext, entities, repositories, migrations
├── ImageCompressor.Storage/           # S3 / MinIO storage
├── ImageCompressor.Models/            # Request / response DTOs
├── ImageCompressor.Exceptions/        # Shared exception (ApiException)
├── ImageCompressor.Tests/             # xUnit tests
└── docs/screenshots/                  # Images used in this README
```

## Security notes

- The JWT is stored **only** in an `HttpOnly`, `SameSite=Strict` cookie and is never returned in a response body.
- Sessions live in Redis, so logging out revokes a session immediately.
- Passwords are hashed with salted PBKDF2-HMAC-SHA512 (ASP.NET Core Identity `PasswordHasher`, 210 000 iterations). Old unsalted SHA-256 hashes are upgraded automatically on the next login.
- Login returns the same error, in about the same time, for an unknown user and a wrong password, so usernames cannot be enumerated.
- S3 object keys are generated on the server. Client file names are never used as storage paths.
- Each user can access only their own images. Other users' images return `404`.

## Roadmap

- [x] Salted password hashing
- [x] Deleting images from history
- [x] Upload limits (4 GB, 100 megapixels)
- [x] Background processing with RabbitMQ and live updates with SignalR
- [x] Format conversion, HEIC/AVIF support, keeping originals
- [x] Compression and conversion as separate tools with their own histories
- [x] Packages aligned with .NET 9 (EF Core 9, Npgsql 9)
- [x] Controller and integration tests
- [x] Transactional outbox for queuing and status events
- [x] Docker images for the API, the worker and migrations, the whole app in Docker Compose
- [x] Upload progress bar for large files
- [x] Zoom in the before/after slider for close inspection
- [x] Video compression to MP4 (H.264)
