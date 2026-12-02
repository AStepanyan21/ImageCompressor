import { act, screen, fireEvent, waitFor, within } from '@testing-library/react'
import { describe, it, expect, vi, beforeEach } from 'vitest'
import { Upload } from './Upload'
import { ApiError, AuthService, ImageService, type CompressedImage } from '../services/api'
import { makeImage, renderWithProviders } from '../test/utils'

vi.mock('../services/api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('../services/api')>()
  return {
    ...actual,
    AuthService: { register: vi.fn(), login: vi.fn(), logout: vi.fn(), me: vi.fn() },
    ImageService: { upload: vi.fn(), list: vi.fn(), get: vi.fn(), remove: vi.fn() },
  }
})

// The real hook opens a SignalR connection; tests push updates through the captured handler instead.
let pushImageUpdate: ((image: CompressedImage) => void) | null = null
vi.mock('../realtime/useImageUpdates', () => ({
  useImageUpdates: ({ onImageUpdated }: { onImageUpdated: (image: CompressedImage) => void }) => {
    pushImageUpdate = onImageUpdated
  },
}))

const jpeg = () => new File(['x'.repeat(2048)], 'photo.jpg', { type: 'image/jpeg' })

function selectFile(file: File) {
  fireEvent.change(screen.getByTestId('file-input'), { target: { files: [file] } })
}

describe('Upload page', () => {
  beforeEach(() => {
    vi.mocked(AuthService.me).mockResolvedValue({ username: 'testuser' })
    vi.mocked(ImageService.list).mockResolvedValue([])
  })

  it('renders the form with default quality 75 and disabled submit', async () => {
    renderWithProviders(<Upload />)
    expect(screen.getByRole('heading', { name: 'Compress an image' })).toBeInTheDocument()
    expect(screen.getByLabelText('Quality')).toHaveValue('75')
    expect(screen.getByRole('button', { name: 'Compress' })).toBeDisabled()
    expect(await screen.findByText(/No compressed images yet/)).toBeInTheDocument()
  })

  it('rejects non-image files', async () => {
    renderWithProviders(<Upload />)
    selectFile(new File(['content'], 'notes.txt', { type: 'text/plain' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Please select an image file')
    expect(screen.getByRole('button', { name: 'Compress' })).toBeDisabled()
  })

  it('shows a preview of the selected image', async () => {
    renderWithProviders(<Upload />)
    selectFile(jpeg())
    expect(await screen.findByAltText('Preview')).toBeInTheDocument()
    expect(screen.getByText('photo.jpg')).toBeInTheDocument()
  })

  it('uploads, shows the queued state and the result once the hub reports completion', async () => {
    const pending = makeImage({
      id: 7, status: 'Pending', originalSize: 2048, compressedSize: 0, quality: 40,
      contentType: '', url: null, downloadUrl: null,
    })
    vi.mocked(ImageService.upload).mockResolvedValue(pending)

    renderWithProviders(<Upload />)
    await screen.findByText(/No compressed images yet/)

    selectFile(jpeg())
    fireEvent.change(screen.getByLabelText('Quality'), { target: { value: '40' } })
    fireEvent.click(screen.getByRole('button', { name: 'Compress' }))

    await waitFor(() => expect(ImageService.upload).toHaveBeenCalledWith(expect.any(File), 40, null))
    expect(await screen.findByText('Queued for compression…')).toBeInTheDocument()
    expect(within(screen.getByRole('region', { name: 'Upload history' })).getByText('Queued')).toBeInTheDocument()

    act(() => pushImageUpdate?.(makeImage({ id: 7, originalSize: 2048, compressedSize: 512, quality: 40 })))

    expect(await screen.findByRole('heading', { name: 'Done!' })).toBeInTheDocument()
    expect(screen.getByText('Saved 75%')).toBeInTheDocument()
    expect(await screen.findByRole('slider', { name: /Comparison divider/ })).toHaveAttribute('aria-valuenow', '50')

    const history = screen.getByRole('region', { name: 'Upload history' })
    expect(within(history).getByText('photo.jpg')).toBeInTheDocument()
    expect(within(history).getByRole('link', { name: 'Download' })).toHaveAttribute(
      'href',
      '/api/image/1/content?download=true',
    )
  })

  it('shows an error when the server cannot read the image', async () => {
    vi.mocked(ImageService.upload).mockRejectedValue(new ApiError('File is not a supported image', 400))
    renderWithProviders(<Upload />)
    selectFile(jpeg())
    fireEvent.click(screen.getByRole('button', { name: 'Compress' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('could not be read as an image')
  })

  it('renders the history loaded from the API', async () => {
    vi.mocked(ImageService.list).mockResolvedValue([
      makeImage({ id: 2, originalFileName: 'second.png' }),
      makeImage({ id: 1, originalFileName: 'first.jpg' }),
    ])
    renderWithProviders(<Upload />)

    const items = await screen.findAllByRole('listitem')
    expect(items).toHaveLength(2)
    expect(items[0]).toHaveTextContent('second.png')
    expect(items[0]).toHaveTextContent('Quality 75')
  })

  it('offers retry when history fails to load', async () => {
    vi.mocked(ImageService.list).mockRejectedValueOnce(new ApiError('boom', 500))
    renderWithProviders(<Upload />)

    fireEvent.click(await screen.findByRole('button', { name: 'Retry' }))
    expect(await screen.findByText(/No compressed images yet/)).toBeInTheDocument()
    expect(ImageService.list).toHaveBeenCalledTimes(2)
  })

  it('sends the chosen output format', async () => {
    vi.mocked(ImageService.upload).mockResolvedValue(makeImage({ id: 3, status: 'Pending', url: null, downloadUrl: null }))
    renderWithProviders(<Upload />)
    selectFile(jpeg())
    fireEvent.change(screen.getByLabelText('Output format'), { target: { value: 'avif' } })
    fireEvent.click(screen.getByRole('button', { name: 'Compress' }))

    await waitFor(() => expect(ImageService.upload).toHaveBeenCalledWith(expect.any(File), 75, 'avif'))
  })

  it('accepts HEIC files even without an image MIME type', async () => {
    renderWithProviders(<Upload />)
    selectFile(new File(['x'], 'IMG_0001.HEIC', { type: '' }))
    expect(await screen.findByText('IMG_0001.HEIC')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Compress' })).toBeEnabled()
  })

  it('rejects files over 4 GB before uploading', async () => {
    renderWithProviders(<Upload />)
    const huge = new File(['x'], 'huge.png', { type: 'image/png' })
    Object.defineProperty(huge, 'size', { value: 4 * 1024 ** 3 + 1 })
    selectFile(huge)

    expect(await screen.findByRole('alert')).toHaveTextContent('maximum size is 4 GB')
    expect(ImageService.upload).not.toHaveBeenCalled()
  })

  it('shows a failed image with its reason', async () => {
    vi.mocked(ImageService.list).mockResolvedValue([
      makeImage({ id: 4, status: 'Failed', errorMessage: 'File is not a supported image', url: null, downloadUrl: null }),
    ])
    renderWithProviders(<Upload />)

    expect(await screen.findByText(/Failed: File is not a supported image/)).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Download' })).not.toBeInTheDocument()
  })

  it('polls images that are still in progress', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    try {
      vi.mocked(ImageService.list).mockResolvedValue([
        makeImage({ id: 9, status: 'Processing', url: null, downloadUrl: null }),
      ])
      vi.mocked(ImageService.get).mockResolvedValue(makeImage({ id: 9 }))
      renderWithProviders(<Upload />)
      expect(await screen.findByText('Processing')).toBeInTheDocument()

      await act(async () => {
        await vi.advanceTimersByTimeAsync(5000)
      })

      expect(ImageService.get).toHaveBeenCalledWith(9)
      expect(await screen.findByRole('link', { name: 'Download' })).toBeInTheDocument()
    } finally {
      vi.useRealTimers()
    }
  })

  it('does not move an image back to an earlier status', async () => {
    vi.mocked(ImageService.list).mockResolvedValue([makeImage({ id: 6 })])
    renderWithProviders(<Upload />)
    await screen.findByRole('link', { name: 'Download' })

    act(() => pushImageUpdate?.(makeImage({ id: 6, status: 'Processing', url: null, downloadUrl: null })))

    expect(screen.getByRole('link', { name: 'Download' })).toBeInTheDocument()
  })

  it('deletes an image after confirmation', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    vi.mocked(ImageService.remove).mockResolvedValue()
    vi.mocked(ImageService.list).mockResolvedValue([makeImage({ id: 5, originalFileName: 'cat.png' })])
    renderWithProviders(<Upload />)

    fireEvent.click(await screen.findByRole('button', { name: 'Delete cat.png' }))

    await waitFor(() => expect(ImageService.remove).toHaveBeenCalledWith(5))
    await waitFor(() => expect(screen.queryByText('cat.png')).not.toBeInTheDocument())
    expect(window.confirm).toHaveBeenCalledWith(expect.stringContaining('cat.png'))
  })

  it('keeps the image when deletion is not confirmed', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(false)
    vi.mocked(ImageService.list).mockResolvedValue([makeImage({ id: 5, originalFileName: 'cat.png' })])
    renderWithProviders(<Upload />)

    fireEvent.click(await screen.findByRole('button', { name: 'Delete cat.png' }))

    expect(ImageService.remove).not.toHaveBeenCalled()
    expect(screen.getByText('cat.png')).toBeInTheDocument()
  })

  it('shows an error when deletion fails', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    vi.mocked(ImageService.remove).mockRejectedValue(new ApiError('boom', 500))
    vi.mocked(ImageService.list).mockResolvedValue([makeImage({ id: 5, originalFileName: 'cat.png' })])
    renderWithProviders(<Upload />)

    fireEvent.click(await screen.findByRole('button', { name: 'Delete cat.png' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Failed to delete the image')
    expect(screen.getByText('cat.png')).toBeInTheDocument()
  })

  it('links the original file when it was kept', async () => {
    vi.mocked(ImageService.list).mockResolvedValue([
      makeImage({ id: 2 }),
      makeImage({ id: 1, originalFileName: 'old.jpg', originalUrl: null, originalDownloadUrl: null }),
    ])
    renderWithProviders(<Upload />)

    const items = await screen.findAllByRole('listitem')
    expect(within(items[0]).getByRole('link', { name: 'Original' })).toHaveAttribute('href', '/api/image/1/original?download=true')
    expect(within(items[1]).queryByRole('link', { name: 'Original' })).not.toBeInTheDocument()
    expect(items[1]).toHaveTextContent('Original not kept')
  })
})
