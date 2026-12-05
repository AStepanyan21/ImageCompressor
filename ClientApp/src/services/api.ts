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

/** Compression keeps the format and trades quality for size; conversion changes the format. */
export type ImageOperation = 'Compress' | 'Convert'

/** Output formats accepted by the conversion endpoint (`format` field). */
export const OUTPUT_FORMATS = ['jpeg', 'png', 'webp', 'avif', 'gif', 'bmp', 'tiff'] as const
export type OutputFormat = (typeof OUTPUT_FORMATS)[number]

/** Formats with a quality setting; the others are converted losslessly. */
export const LOSSY_FORMATS: readonly OutputFormat[] = ['jpeg', 'webp', 'avif']
export const isLossyFormat = (format: OutputFormat) => LOSSY_FORMATS.includes(format)

/** MIME type the API reports for each output format. */
export const FORMAT_MIME_TYPES: Record<OutputFormat, string> = {
  jpeg: 'image/jpeg',
  png: 'image/png',
  webp: 'image/webp',
  avif: 'image/avif',
  gif: 'image/gif',
  bmp: 'image/bmp',
  tiff: 'image/tiff',
}

/** Upload limit enforced by the API (4 GiB). */
export const MAX_FILE_SIZE = 4 * 1024 ** 3

/** One compression or conversion: the original ("before") and its result ("after"). */
export interface ProcessedImage {
  id: number
  operation: ImageOperation
  originalFileName: string
  status: ImageStatus
  /** Why processing failed (only for "Failed"). */
  errorMessage?: string | null
  /** MIME type of the result; empty until completed. */
  resultContentType: string
  originalContentType?: string | null
  originalSize: number
  resultSize: number
  /** Encoder quality; null for conversions to lossless formats. */
  quality: number | null
  /** Output format of a conversion; null for compression. */
  targetFormat?: string | null
  createdAt: string
  processedAt?: string | null
  /** Relative URL to view the result; null until completed. */
  url: string | null
  /** Relative URL that downloads the result; null until completed. */
  downloadUrl: string | null
  /** Relative URL to view the original; null for images uploaded before originals were kept. */
  originalUrl: string | null
  originalDownloadUrl: string | null
}

export const isInProgress = (image: ProcessedImage) => image.status === 'Pending' || image.status === 'Processing'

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
  /** Uploads the original and queues its compression in the same format; the result is in "Pending" state. */
  compress(file: File, quality: number): Promise<ProcessedImage> {
    const formData = new FormData()
    formData.append('file', file)
    formData.append('quality', String(quality))
    return request('/api/image/compress', { method: 'POST', body: formData })
  },

  /** Uploads the original and queues its conversion; quality only matters for lossy formats. */
  convert(file: File, format: OutputFormat, quality: number | null = null): Promise<ProcessedImage> {
    const formData = new FormData()
    formData.append('file', file)
    formData.append('format', format)
    if (quality !== null) formData.append('quality', String(quality))
    return request('/api/image/convert', { method: 'POST', body: formData })
  },

  /** History of one operation (or all of them), newest first. */
  list(operation?: ImageOperation): Promise<ProcessedImage[]> {
    return request(operation ? `/api/image?operation=${operation.toLowerCase()}` : '/api/image')
  },

  get(id: number): Promise<ProcessedImage> {
    return request(`/api/image/${id}`)
  },

  async remove(id: number): Promise<void> {
    await request(`/api/image/${id}`, { method: 'DELETE' })
  },
}
