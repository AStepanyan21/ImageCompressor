<div align="center">

# ◧ ImageCompressor

**Make images lighter without changing their format.**

A full-stack web app for compressing JPEG, PNG, WebP and GIF images. You pick the quality and compare the original with the result using a before/after slider. Your compression history is saved to your account.

![.NET 9](https://img.shields.io/badge/.NET-9-512BD4?logo=dotnet&logoColor=white)
![React 19](https://img.shields.io/badge/React-19-61DAFB?logo=react&logoColor=black)
![Vite](https://img.shields.io/badge/Vite-8-646CFF?logo=vite&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-17-4169E1?logo=postgresql&logoColor=white)
![Redis](https://img.shields.io/badge/Redis-sessions-DC382D?logo=redis&logoColor=white)
![MinIO](https://img.shields.io/badge/MinIO-S3_storage-C72E49?logo=minio&logoColor=white)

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

- 🗜️ **Format-preserving compression**: a JPEG stays a JPEG and a PNG stays a PNG. The result is never larger than the original.
- 🎚️ **Adjustable quality** from 1 to 100 (default 75) using a slider.
- ↔️ **Before/after slider**: drag the divider with a mouse, a finger or the keyboard to compare the original with the result.
- 🖼️ **Upload history** with thumbnails, sizes, savings and quality. A full-screen viewer supports arrow-key navigation.
- 📥 **Downloads** use the original file name with a `-compressed` suffix.
- 🔐 **Accounts**: sign-up and login with an HttpOnly JWT cookie and server-side sessions in Redis.
- 🔒 **Private storage**: images are streamed through the API with per-user access checks, so the bucket is never public.
- 🌍 **English and Russian UI**, switchable at runtime. The choice is remembered.
- 🌗 **Light and dark themes** follow the system setting. The layout is responsive down to phone screens.
- 📦 **No upload size limit**: large files are accepted.

## Screenshots

| Upload & history | Full-screen viewer |
| :---: | :---: |
| <img src="docs/screenshots/history.png" alt="Upload form with quality slider and upload history" width="420"> | <img src="docs/screenshots/viewer.png" alt="Full-screen image viewer opened from the history" width="420"> |
| **Login** | **Mobile (Russian UI)** |
| <img src="docs/screenshots/login.png" alt="Login form" width="420"> | <img src="docs/screenshots/mobile.png" alt="Compression result on a phone with the Russian interface" width="200"> |

## Tech stack

| Layer | Technologies |
| --- | --- |
| **Frontend** | React 19, TypeScript, React Router 7, Vite 8, Vitest + Testing Library, oxlint |
| **Backend** | ASP.NET Core (.NET 9), JWT bearer auth (read from a cookie), Swagger |
| **Image processing** | [SixLabors.ImageSharp](https://github.com/SixLabors/ImageSharp) 4 |
| **Data** | PostgreSQL 17 + EF Core 8 (Npgsql) |
| **Sessions** | Redis (`IDistributedCache`) |
| **Storage** | MinIO / any S3-compatible storage (AWS SDK for .NET) |
| **Tests** | xUnit + Moq on the backend, Vitest + jsdom on the frontend |

## Architecture

```mermaid
flowchart LR
    subgraph Browser
        SPA["React SPA<br/>(Vite)"]
    end

    subgraph API["ASP.NET Core API"]
        Auth["AuthController<br/>/api/auth/*"]
        Img["ImageController<br/>/api/image/*"]
        Comp["ImageCompressionService<br/>(ImageSharp)"]
    end

    PG[("PostgreSQL<br/>users, image records")]
    RD[("Redis<br/>sessions")]
    S3[("MinIO / S3<br/>compressed files")]

    SPA -- "same-origin /api<br/>HttpOnly cookie" --> Auth
    SPA --> Img
    Auth --> PG
    Auth --> RD
    Img --> Comp
    Img --> PG
    Img --> S3
```

**An upload, step by step:**

1. The SPA sends the file and the chosen quality to `POST /api/image/upload`.
2. The API checks the session cookie: the JWT carries a session id, and the session itself lives in Redis.
3. ImageSharp decodes the image, applies EXIF orientation, strips metadata and re-encodes it in the same format.
4. The result is stored in S3 under a server-generated key, `compressed/{userId}/{guid}.{ext}`, and the metadata goes to PostgreSQL.
5. The SPA shows the before/after slider and adds the image to the history. The image itself is served through `GET /api/image/{id}/content`.

The SPA always calls the API with **relative** `/api/...` URLs. In development Vite proxies them to the API. In production the API serves the built SPA from `wwwroot`. Because the SPA and the API share one origin, the `SameSite=Strict` auth cookie works without any CORS setup.

## Getting started

### Prerequisites

- [.NET SDK 9](https://dotnet.microsoft.com/download)
- [Node.js](https://nodejs.org/) 20.19+ or 22.12+ and npm
- [Docker](https://www.docker.com/) with Docker Compose
- The EF Core CLI:

```bash
dotnet tool install --global dotnet-ef
```

### 1. Start the infrastructure

PostgreSQL, Redis and MinIO are defined in [`ImageCompressor/docker-compose.yml`](ImageCompressor/docker-compose.yml):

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

Environment variables used by Docker Compose and the init script:

| Variable | Default | Used by |
| --- | --- | --- |
| `MINIO_ROOT_USER` / `MINIO_ROOT_PASSWORD` | `minioadmin` | MinIO container |
| `MINIO_BUCKET` | `mybucket` | `minio-init.sh` |
| `MINIO_WAIT_TIMEOUT` | `60` | `minio-init.sh` (seconds) |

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
| `POST` | `/api/image/upload` 🔒 | `multipart/form-data` with a `file` and an optional `quality` (1–100, default `75`). Returns the image record. |
| `GET` | `/api/image` 🔒 | Lists the current user's compressed images, newest first. |
| `GET` | `/api/image/{id}/content` 🔒 | Streams the compressed image. Add `?download=true` to download it as an attachment. |

<details>
<summary>Example: upload with curl</summary>

```bash
# Log in and store the cookie
curl -c cookies.txt -H 'Content-Type: application/json' \
  -d '{"username":"alice","password":"secret"}' \
  http://localhost:5114/api/auth/login

# Compress an image with quality 60
curl -b cookies.txt -F file=@photo.jpg -F quality=60 \
  http://localhost:5114/api/image/upload
```

```json
{
  "id": 42,
  "originalFileName": "photo.jpg",
  "contentType": "image/jpeg",
  "originalSize": 1786144,
  "compressedSize": 101234,
  "quality": 60,
  "createdAt": "2026-11-30T14:06:00Z",
  "url": "/api/image/42/content",
  "downloadUrl": "/api/image/42/content?download=true"
}
```

</details>

## How compression works

| Format | What happens |
| --- | --- |
| **JPEG** | Re-encoded with the chosen quality |
| **WebP** | Lossy with the chosen quality; quality `100` switches to lossless |
| **PNG** | Below `100`, quantized to an optimized palette of 16–256 colors (similar to pngquant). At `100`, lossless with maximum compression. |
| **GIF** | Palette reduced to 16–256 colors depending on quality |
| **BMP, TIFF, others** | Re-encoded with the default encoder of the same format |

For every format:

- **EXIF orientation is applied** to the pixels before metadata is removed, so photos never end up rotated.
- **EXIF, IPTC and XMP metadata is stripped**, including camera data and GPS. The ICC color profile is kept so colors stay correct.
- **The result is never worse than the input.** If re-encoding does not make the file smaller, the original bytes are kept.
- **Unsupported or corrupted files**, including HEIC, get a clear `400` error.

Here is what that looks like on real images:

| Image | Quality | Original | Compressed | Saved |
| --- | ---: | ---: | ---: | ---: |
| JPEG photo, 1600 px | 75 | 1.7 MB | 113 KB | 94 % |
| JPEG photo, 1600 px | 30 | 1.7 MB | 81 KB | 95 % |
| PNG, 800 px | 60 | 522 KB | 154 KB | 70 % |

## Testing

```bash
dotnet test ImageCompressor.sln
```

```bash
cd ClientApp && npm test && npm run lint
```

- **Backend:** compression for each format, metadata stripping, quality validation, broken and empty files, and the auth service.
- **Frontend:** the API client, login and registration forms, route guards, the upload flow, the before/after slider (mouse and keyboard), the image viewer and language switching.

## Project structure

```text
ImageCompressor/
├── ClientApp/                         # React + Vite SPA
│   └── src/
│       ├── auth/                      # AuthContext, route guards
│       ├── components/                # UploadForm, ImageCompare, ImageViewer, ImageHistory, …
│       ├── i18n/                      # EN / RU translations
│       ├── pages/                     # Login, Register, Upload
│       └── services/api.ts            # Typed API client
├── ImageCompressor/                   # ASP.NET Core host: controllers, config, Docker
│   ├── docker-compose.yml             # PostgreSQL, Redis, MinIO
│   └── scripts/minio-init.sh          # Bucket initialization
├── ImageCompressor.Authorization/     # JWT cookie auth, Redis sessions
├── ImageCompressor.Core/              # Image compression (ImageSharp)
├── ImageCompressor.EntityFramework/   # DbContext, entities, repositories, migrations
├── ImageCompressor.Storage/           # S3 / MinIO storage
├── ImageCompressor.Models/            # Request / response DTOs
├── ImageCompressor.Exceptions/        # Shared exception + middleware
├── ImageCompressor.Tests/             # xUnit tests
└── docs/screenshots/                  # Images used in this README
```

## Security notes

- The JWT is stored **only** in an `HttpOnly`, `SameSite=Strict` cookie and is never returned in a response body.
- Sessions live in Redis, so logging out revokes a session immediately.
- Login returns the same error for an unknown user and a wrong password, so usernames cannot be enumerated.
- S3 object keys are generated on the server. Client file names are never used as storage paths.
- Each user can access only their own images. Other users' images return `404`.

> [!IMPORTANT]
> Passwords are currently hashed with unsalted SHA-256. Replace this with a proper password hasher (e.g. ASP.NET Core Identity `PasswordHasher`, bcrypt or Argon2) before any production use.

## Roadmap

- [ ] Proper password hashing (see above)
- [ ] Deleting images from history
- [ ] A pixel-dimension limit for uploads (there is no byte-size limit by design)
- [ ] Align the API Dockerfile with .NET 9 and containerize the whole app
- [ ] Controller and integration tests
- [ ] Zoom in the before/after slider for close inspection
