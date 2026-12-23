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

/** Status of an image or a video. */
export type ProcessingStatus = 'Pending' | 'Processing' | 'Completed' | 'Failed'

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
  status: ProcessingStatus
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

export const isInProgress = (item: { status: ProcessingStatus }) =>
  item.status === 'Pending' || item.status === 'Processing'

/** Quality presets accepted by the video endpoint. */
export const VIDEO_PRESETS = ['high', 'balanced', 'small'] as const
export type VideoPreset = (typeof VIDEO_PRESETS)[number]

/** Limits of the shorter side offered for videos. */
export const VIDEO_RESOLUTIONS = [1080, 720] as const

/** One video compression. */
export interface ProcessedVideo {
  id: number
  originalFileName: string
  status: ProcessingStatus
  /** Percent; null while the video waits for its turn (also in "Processing"). */
  progress: number | null
  /** Why processing failed (only for "Failed"). */
  errorMessage?: string | null
  originalContentType: string
  /** MIME type of the result; empty until completed. */
  resultContentType: string
  originalSize: number
  resultSize: number
  preset: VideoPreset
  /** Requested limit of the shorter side; null when the resolution is kept. */
  maxResolution: number | null
  /** Known after processing, if the file stores it. */
  durationSeconds: number | null
  originalWidth: number | null
  originalHeight: number | null
  resultWidth: number | null
  resultHeight: number | null
  createdAt: string
  processedAt?: string | null
  /** Relative URL to play the result; null until completed. */
  url: string | null
  downloadUrl: string | null
  originalDownloadUrl: string
}

// Always same-origin: Vite proxies /api in dev, ASP.NET Core serves the SPA in production.
// This keeps the HttpOnly, SameSite=Strict auth cookie working without CORS.
async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
  let response: Response
  try {
    response = await fetch(path, { credentials: 'same-origin', ...init })
  } catch {
    throw new NetworkError()
  }

  return parseResponse<T>(response.ok, response.status, response.statusText, await response.text())
}

function parseResponse<T>(ok: boolean, status: number, statusText: string, text: string): T {
  if (!ok) throw new ApiError(errorMessage(text) || statusText || 'Request failed', status)
  return (text ? JSON.parse(text) : undefined) as T
}

/** The `message` of an API error body, if there is one (a proxy may answer with HTML). */
function errorMessage(text: string): string | null {
  try {
    const message = JSON.parse(text)?.message
    return typeof message === 'string' ? message : null
  } catch {
    return null
  }
}

/** Called while a file is being sent, with the sent share from 0 to 1. */
export type UploadProgressHandler = (ratio: number) => void

/** POSTs a form with XMLHttpRequest, because `fetch` cannot report upload progress. */
function upload<T>(path: string, formData: FormData, onProgress?: UploadProgressHandler): Promise<T> {
  return new Promise((resolve, reject) => {
    const xhr = new XMLHttpRequest()
    xhr.open('POST', path)
    if (onProgress) {
      xhr.upload.onprogress = (e) => {
        if (e.lengthComputable && e.total > 0) onProgress(e.loaded / e.total)
      }
      xhr.upload.onload = () => onProgress(1)
    }
    xhr.onload = () => {
      try {
        resolve(parseResponse<T>(xhr.status >= 200 && xhr.status < 300, xhr.status, xhr.statusText, xhr.responseText))
      } catch (err) {
        reject(err)
      }
    }
    xhr.onerror = xhr.onabort = xhr.ontimeout = () => reject(new NetworkError())
    xhr.send(formData)
  })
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
  compress(file: File, quality: number, onProgress?: UploadProgressHandler): Promise<ProcessedImage> {
    const formData = new FormData()
    formData.append('file', file)
    formData.append('quality', String(quality))
    return upload('/api/image/compress', formData, onProgress)
  },

  /** Uploads the original and queues its conversion; quality only matters for lossy formats. */
  convert(
    file: File,
    format: OutputFormat,
    quality: number | null = null,
    onProgress?: UploadProgressHandler,
  ): Promise<ProcessedImage> {
    const formData = new FormData()
    formData.append('file', file)
    formData.append('format', format)
    if (quality !== null) formData.append('quality', String(quality))
    return upload('/api/image/convert', formData, onProgress)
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

export const VideoService = {
  /** Uploads the original and queues its compression to MP4; the result is in "Pending" state. */
  compress(
    file: File,
    preset: VideoPreset,
    maxResolution: number | null = null,
    onProgress?: UploadProgressHandler,
  ): Promise<ProcessedVideo> {
    const formData = new FormData()
    formData.append('file', file)
    formData.append('preset', preset)
    if (maxResolution !== null) formData.append('maxResolution', String(maxResolution))
    return upload('/api/video/compress', formData, onProgress)
  },

  /** Newest first. */
  list(): Promise<ProcessedVideo[]> {
    return request('/api/video')
  },

  get(id: number): Promise<ProcessedVideo> {
    return request(`/api/video/${id}`)
  },

  /** Also stops processing that is still running. */
  async remove(id: number): Promise<void> {
    await request(`/api/video/${id}`, { method: 'DELETE' })
  },
}
