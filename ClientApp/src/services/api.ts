/** Error returned by the API with a non-2xx status. */
export class ApiError extends Error {
  readonly status: number

  constructor(message: string, status: number) {
    super(message)
    this.name = 'ApiError'
    this.status = status
  }
}

/** The request never reached the server (offline, DNS, proxy down, ...). */
export class NetworkError extends Error {
  constructor() {
    super('Network error')
    this.name = 'NetworkError'
  }
}

export interface CurrentUser {
  username: string
}

export type ImageStatus = 'Pending' | 'Processing' | 'Completed' | 'Failed'

/** Output formats accepted by the API (`format` field of the upload). */
export const OUTPUT_FORMATS = ['jpeg', 'png', 'webp', 'avif', 'gif', 'bmp', 'tiff'] as const
export type OutputFormat = (typeof OUTPUT_FORMATS)[number]

/** Upload limit enforced by the API (4 GiB). */
export const MAX_FILE_SIZE = 4 * 1024 ** 3

export interface CompressedImage {
  id: number
  originalFileName: string
  status: ImageStatus
  /** Why processing failed (only for "Failed"). */
  errorMessage?: string | null
  /** MIME type of the compressed image; empty until completed. */
  contentType: string
  originalContentType?: string | null
  originalSize: number
  compressedSize: number
  quality: number
  /** Requested output format; null keeps the source format. */
  targetFormat?: string | null
  createdAt: string
  processedAt?: string | null
  /** Relative URL to view the compressed image; null until completed. */
  url: string | null
  /** Relative URL that downloads the compressed image; null until completed. */
  downloadUrl: string | null
  /** Relative URL to view the original; null for images uploaded before originals were kept. */
  originalUrl: string | null
  originalDownloadUrl: string | null
}

export const isInProgress = (image: CompressedImage) => image.status === 'Pending' || image.status === 'Processing'

// Always same-origin: Vite proxies /api in dev, ASP.NET Core serves the SPA in production.
// This keeps the HttpOnly, SameSite=Strict auth cookie working without CORS.
async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
  let response: Response
  try {
    response = await fetch(path, { credentials: 'same-origin', ...init })
  } catch {
    throw new NetworkError()
  }

  if (!response.ok) {
    const data = await response.json().catch(() => null)
    const message = (data && typeof data.message === 'string' && data.message) || response.statusText || 'Request failed'
    throw new ApiError(message, response.status)
  }

  const text = await response.text()
  return (text ? JSON.parse(text) : undefined) as T
}

function postJson<T>(path: string, body: unknown): Promise<T> {
  return request<T>(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  })
}

export const AuthService = {
  register(username: string, password: string, confirmPassword: string): Promise<CurrentUser> {
    return postJson('/api/auth/register', { username, password, confirmPassword })
  },

  login(username: string, password: string): Promise<CurrentUser> {
    return postJson('/api/auth/login', { username, password })
  },

  async logout(): Promise<void> {
    await request('/api/auth/logout', { method: 'POST' })
  },

  /** Returns the current user, or null when there is no valid session. */
  async me(): Promise<CurrentUser | null> {
    try {
      return await request<CurrentUser>('/api/auth/me')
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) return null
      throw err
    }
  },
}

export const ImageService = {
  /** Uploads the original and queues it for compression; the result is in "Pending" state. */
  upload(file: File, quality: number, format: OutputFormat | null = null): Promise<CompressedImage> {
    const formData = new FormData()
    formData.append('file', file)
    formData.append('quality', String(quality))
    if (format) formData.append('format', format)
    return request('/api/image/upload', { method: 'POST', body: formData })
  },

  list(): Promise<CompressedImage[]> {
    return request('/api/image')
  },

  get(id: number): Promise<CompressedImage> {
    return request(`/api/image/${id}`)
  },

  async remove(id: number): Promise<void> {
    await request(`/api/image/${id}`, { method: 'DELETE' })
  },
}
