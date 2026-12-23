import { afterEach, beforeEach, describe, it, expect, vi } from 'vitest'
import { ApiError, AuthService, ImageService, NetworkError, VideoService } from './api'
import { jsonResponse, makeImage } from '../test/utils'

function mockFetch(response: Response | Promise<Response>) {
  return vi.spyOn(globalThis, 'fetch').mockImplementation(() => Promise.resolve(response))
}

/** Minimal XMLHttpRequest: records the request and lets the test drive its events. */
class FakeXhr {
  static last: FakeXhr
  upload: { onprogress?: (e: Partial<ProgressEvent>) => void; onload?: () => void } = {}
  onload?: () => void
  onerror?: () => void
  status = 0
  statusText = ''
  responseText = ''
  url = ''
  body = new FormData()

  constructor() {
    FakeXhr.last = this
  }

  open(_method: string, url: string) {
    this.url = url
  }

  send(body: FormData) {
    this.body = body
  }

  respond(status: number, body: unknown) {
    this.status = status
    this.responseText = typeof body === 'string' ? body : JSON.stringify(body)
    this.onload?.()
  }
}

describe('AuthService', () => {
  it('register sends username, password and confirmPassword to a same-origin endpoint', async () => {
    const fetchMock = mockFetch(jsonResponse({ username: 'testuser' }))

    const user = await AuthService.register('testuser', 'secret', 'secret')

    expect(user).toEqual({ username: 'testuser' })
    expect(fetchMock).toHaveBeenCalledWith('/api/auth/register', {
      credentials: 'same-origin',
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ username: 'testuser', password: 'secret', confirmPassword: 'secret' }),
    })
  })

  it('login returns the current user', async () => {
    mockFetch(jsonResponse({ username: 'testuser' }))
    await expect(AuthService.login('testuser', 'secret')).resolves.toEqual({ username: 'testuser' })
  })

  it('throws ApiError with server message and status', async () => {
    mockFetch(jsonResponse({ message: 'Invalid username or password' }, 401))

    const error = await AuthService.login('testuser', 'wrong').catch((e) => e)

    expect(error).toBeInstanceOf(ApiError)
    expect(error.status).toBe(401)
    expect(error.message).toBe('Invalid username or password')
  })

  it('throws NetworkError when the server is unreachable', async () => {
    vi.spyOn(globalThis, 'fetch').mockRejectedValue(new TypeError('Failed to fetch'))
    await expect(AuthService.login('a', 'b')).rejects.toBeInstanceOf(NetworkError)
  })

  it('me returns null on 401', async () => {
    mockFetch(jsonResponse({ message: 'Invalid or missing token.' }, 401))
    await expect(AuthService.me()).resolves.toBeNull()
  })

  it('me rethrows other errors', async () => {
    mockFetch(new Response('', { status: 500, statusText: 'Internal Server Error' }))
    await expect(AuthService.me()).rejects.toBeInstanceOf(ApiError)
  })

  it('logout handles an empty response body', async () => {
    const fetchMock = mockFetch(new Response(null, { status: 200 }))
    await expect(AuthService.logout()).resolves.toBeUndefined()
    expect(fetchMock).toHaveBeenCalledWith('/api/auth/logout', { credentials: 'same-origin', method: 'POST' })
  })
})

describe('ImageService', () => {
  beforeEach(() => {
    vi.stubGlobal('XMLHttpRequest', FakeXhr)
  })
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('compress sends the file and quality as multipart form data', async () => {
    const image = makeImage()
    const file = new File(['content'], 'photo.jpg', { type: 'image/jpeg' })

    const result = ImageService.compress(file, 40)
    const { url, body } = FakeXhr.last
    FakeXhr.last.respond(202, image)

    await expect(result).resolves.toEqual(image)
    expect(url).toBe('/api/image/compress')
    expect(body.get('file')).toBeInstanceOf(File)
    expect((body.get('file') as File).name).toBe('photo.jpg')
    expect(body.get('quality')).toBe('40')
    expect(body.has('format')).toBe(false)
  })

  it('convert sends the target format and quality', () => {
    ImageService.convert(new File(['x'], 'photo.heic'), 'webp', 85)

    const { url, body } = FakeXhr.last
    expect(url).toBe('/api/image/convert')
    expect(body.get('format')).toBe('webp')
    expect(body.get('quality')).toBe('85')
  })

  it('convert omits quality for lossless formats', () => {
    ImageService.convert(new File(['x'], 'photo.jpg'), 'png')

    const { body } = FakeXhr.last
    expect(body.get('format')).toBe('png')
    expect(body.has('quality')).toBe(false)
  })

  it('reports the upload progress', () => {
    const onProgress = vi.fn()
    ImageService.compress(new File(['x'], 'photo.jpg'), 75, onProgress)

    FakeXhr.last.upload.onprogress?.({ lengthComputable: true, loaded: 25, total: 100 })
    FakeXhr.last.upload.onprogress?.({ lengthComputable: false, loaded: 30, total: 0 })
    FakeXhr.last.upload.onload?.()

    expect(onProgress.mock.calls).toEqual([[0.25], [1]])
  })

  it('upload errors keep the status and the server message', async () => {
    const rejected = ImageService.compress(new File(['x'], 'photo.jpg'), 75)
    FakeXhr.last.respond(413, { message: 'Too large' })
    await expect(rejected).rejects.toMatchObject({ name: 'ApiError', status: 413, message: 'Too large' })

    const badGateway = ImageService.compress(new File(['x'], 'photo.jpg'), 75)
    FakeXhr.last.respond(502, '<html>Bad gateway</html>')
    await expect(badGateway).rejects.toMatchObject({ name: 'ApiError', status: 502 })
  })

  it('upload throws NetworkError when the connection is lost', async () => {
    const result = ImageService.compress(new File(['x'], 'photo.jpg'), 75)
    FakeXhr.last.onerror?.()
    await expect(result).rejects.toBeInstanceOf(NetworkError)
  })

  it('list filters by operation', async () => {
    const fetchMock = mockFetch(jsonResponse([]))
    await ImageService.list('Convert')
    expect(fetchMock).toHaveBeenCalledWith('/api/image?operation=convert', { credentials: 'same-origin' })
  })

  it('get loads a single image', async () => {
    const fetchMock = mockFetch(jsonResponse(makeImage({ id: 5 })))
    await expect(ImageService.get(5)).resolves.toMatchObject({ id: 5 })
    expect(fetchMock).toHaveBeenCalledWith('/api/image/5', { credentials: 'same-origin' })
  })

  it('remove sends DELETE and accepts 204', async () => {
    const fetchMock = mockFetch(new Response(null, { status: 204 }))
    await expect(ImageService.remove(5)).resolves.toBeUndefined()
    expect(fetchMock).toHaveBeenCalledWith('/api/image/5', { credentials: 'same-origin', method: 'DELETE' })
  })

  it('list returns processed images', async () => {
    mockFetch(jsonResponse([makeImage({ id: 2 }), makeImage({ id: 1 })]))
    const images = await ImageService.list()
    expect(images.map((i) => i.id)).toEqual([2, 1])
  })
})

describe('VideoService', () => {
  beforeEach(() => {
    vi.stubGlobal('XMLHttpRequest', FakeXhr)
  })
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('compress sends the preset, and the resolution only when it is limited', () => {
    const file = new File(['x'], 'clip.mov', { type: 'video/quicktime' })

    VideoService.compress(file, 'small', 720)
    expect(FakeXhr.last.url).toBe('/api/video/compress')
    expect(FakeXhr.last.body.get('preset')).toBe('small')
    expect(FakeXhr.last.body.get('maxResolution')).toBe('720')

    VideoService.compress(file, 'high')
    expect(FakeXhr.last.body.has('maxResolution')).toBe(false)
  })
})
