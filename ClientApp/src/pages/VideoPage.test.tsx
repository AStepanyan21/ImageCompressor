import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { VideoPage } from './VideoPage'
import { ApiError, AuthService, VideoService, type ProcessedVideo } from '../services/api'
import { makeVideo, renderWithProviders } from '../test/utils'

vi.mock('../services/api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('../services/api')>()
  return {
    ...actual,
    AuthService: { register: vi.fn(), login: vi.fn(), logout: vi.fn(), me: vi.fn() },
    VideoService: { compress: vi.fn(), list: vi.fn(), get: vi.fn(), remove: vi.fn() },
  }
})

// The real hook opens a SignalR connection; tests push updates through the captured handler instead.
let pushVideoUpdate: ((video: ProcessedVideo) => void) | null = null
vi.mock('../realtime/useImageUpdates', () => ({
  useImageUpdates: ({ onVideoUpdated }: { onVideoUpdated: (video: ProcessedVideo) => void }) => {
    pushVideoUpdate = onVideoUpdated
  },
}))

const pending = (overrides: Partial<ProcessedVideo> = {}) =>
  makeVideo({ id: 7, status: 'Pending', progress: null, resultSize: 0, url: null, downloadUrl: null, ...overrides })

function selectFile(file: File) {
  fireEvent.change(screen.getByTestId('file-input'), { target: { files: [file] } })
}

const clip = () => new File(['x'.repeat(4096)], 'clip.mov', { type: 'video/quicktime' })
const historySection = () => within(screen.getByRole('region', { name: 'Video history' }))
const compressButton = () => screen.getByRole('button', { name: 'Compress' })

describe('Video page', () => {
  beforeEach(() => {
    vi.mocked(AuthService.me).mockResolvedValue({ username: 'testuser' })
    vi.mocked(VideoService.list).mockResolvedValue([])
  })

  it('uploads with the chosen settings and shows live progress up to the player', async () => {
    vi.mocked(VideoService.compress).mockResolvedValue(pending())
    renderWithProviders(<VideoPage />)
    await screen.findByText(/No compressed videos yet/)
    expect(compressButton()).toBeDisabled()
    expect(screen.getByRole('radio', { name: /Balanced/ })).toBeChecked()

    selectFile(clip())
    fireEvent.click(screen.getByRole('radio', { name: /Small file/ }))
    fireEvent.change(screen.getByLabelText('Resolution'), { target: { value: '720' } })
    fireEvent.click(compressButton())

    await waitFor(() =>
      expect(VideoService.compress).toHaveBeenCalledWith(expect.any(File), 'small', 720, expect.any(Function)))
    const bar = await screen.findByRole('progressbar', { name: 'Compression progress' })
    expect(bar).not.toHaveAttribute('value')
    expect(screen.getByText('Waiting in the queue…')).toBeInTheDocument()

    act(() => pushVideoUpdate?.(pending({ status: 'Processing', progress: 42 })))
    expect(bar).toHaveAttribute('value', '42')
    expect(historySection().getByText(/Processing · 42%/)).toBeInTheDocument()

    act(() => pushVideoUpdate?.(makeVideo({ id: 7, maxResolution: 720, resultWidth: 1280, resultHeight: 720 })))
    expect(screen.getByLabelText('Compressed video clip.mov')).toHaveAttribute('src', '/api/video/1/content')
    expect(screen.getByText('Saved 75%')).toBeInTheDocument()
    expect(screen.getByText('1920×1080 → 1280×720')).toBeInTheDocument()
    expect(screen.getByText('1:23')).toBeInTheDocument()
  })

  it('scrolls to the progress after the upload', async () => {
    const scrollIntoView = vi.fn()
    Element.prototype.scrollIntoView = scrollIntoView
    try {
      vi.mocked(VideoService.compress).mockResolvedValue(pending())
      renderWithProviders(<VideoPage />)
      selectFile(clip())
      fireEvent.click(compressButton())

      const bar = await screen.findByRole('progressbar', { name: 'Compression progress' })
      await waitFor(() => expect(scrollIntoView).toHaveBeenCalledOnce())
      expect(scrollIntoView.mock.contexts[0]).toContainElement(bar)
    } finally {
      // jsdom does not implement it
      Reflect.deleteProperty(Element.prototype, 'scrollIntoView')
    }
  })

  it('rejects other files, but accepts MKV without a MIME type', async () => {
    renderWithProviders(<VideoPage />)
    selectFile(new File(['x'], 'photo.jpg', { type: 'image/jpeg' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('MP4, MOV, MKV or WebM')

    selectFile(new File(['x'], 'movie.MKV', { type: '' }))
    expect(await screen.findByText('movie.MKV')).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(compressButton()).toBeEnabled()
  })

  it('keeps the file when the upload fails', async () => {
    vi.mocked(VideoService.compress).mockRejectedValue(new ApiError('File is not a supported video', 400))
    renderWithProviders(<VideoPage />)
    selectFile(clip())
    fireEvent.click(compressButton())

    expect(await screen.findByRole('alert')).toHaveTextContent('could not be read as a video')
    expect(screen.getByText('clip.mov')).toBeInTheDocument()
  })

  it('cancels processing after a confirmation', async () => {
    vi.mocked(VideoService.list).mockResolvedValue([pending({ status: 'Processing', progress: 10 })])
    vi.mocked(VideoService.remove).mockResolvedValue()
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    renderWithProviders(<VideoPage />)
    fireEvent.click(await screen.findByRole('button', { name: 'Open clip.mov' }))

    fireEvent.click(screen.getByRole('button', { name: 'Cancel' }))
    expect(VideoService.remove).not.toHaveBeenCalled()

    confirm.mockReturnValue(true)
    fireEvent.click(screen.getByRole('button', { name: 'Cancel' }))
    await waitFor(() => expect(screen.queryByRole('progressbar')).not.toBeInTheDocument())
    expect(VideoService.remove).toHaveBeenCalledWith(7)
    expect(screen.getByText(/No compressed videos yet/)).toBeInTheDocument()
  })

  it('opens a finished video from the history and explains when it cannot be played', async () => {
    vi.mocked(VideoService.list).mockResolvedValue([makeVideo({ resultSize: 4096 })])
    renderWithProviders(<VideoPage />)
    fireEvent.click(await screen.findByRole('button', { name: 'Open clip.mov' }))
    expect(screen.getByText(/did not get smaller/)).toBeInTheDocument()

    fireEvent.error(screen.getByLabelText('Compressed video clip.mov'))
    expect(screen.getByText(/cannot play this video/)).toBeInTheDocument()
  })

  it('shows why a video failed', async () => {
    vi.mocked(VideoService.list).mockResolvedValue([
      pending({ status: 'Failed', errorMessage: 'Video is too long. The maximum duration is 60 minutes' }),
    ])
    renderWithProviders(<VideoPage />)
    expect(await screen.findByText(/Failed: Video is too long/)).toBeInTheDocument()
  })
})
