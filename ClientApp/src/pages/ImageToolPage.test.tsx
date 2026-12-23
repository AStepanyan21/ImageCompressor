import { act, screen, fireEvent, waitFor, within } from '@testing-library/react'
import { describe, it, expect, vi, beforeEach } from 'vitest'
import { ImageToolPage } from './ImageToolPage'
import { ApiError, AuthService, ImageService, type ProcessedImage } from '../services/api'
import { makeImage, renderWithProviders } from '../test/utils'

vi.mock('../services/api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('../services/api')>()
  return {
    ...actual,
    AuthService: { register: vi.fn(), login: vi.fn(), logout: vi.fn(), me: vi.fn() },
    ImageService: { compress: vi.fn(), convert: vi.fn(), list: vi.fn(), get: vi.fn(), remove: vi.fn() },
  }
})

// The real hook opens a SignalR connection; tests push updates through the captured handler instead.
let pushImageUpdate: ((image: ProcessedImage) => void) | null = null
vi.mock('../realtime/useImageUpdates', () => ({
  useImageUpdates: ({ onImageUpdated }: { onImageUpdated: (image: ProcessedImage) => void }) => {
    pushImageUpdate = onImageUpdated
  },
}))

const jpeg = () => new File(['x'.repeat(2048)], 'photo.jpg', { type: 'image/jpeg' })

function selectFile(file: File) {
  fireEvent.change(screen.getByTestId('file-input'), { target: { files: [file] } })
}

const Upload = () => <ImageToolPage operation="Compress" />
const Convert = () => <ImageToolPage operation="Convert" />

describe('Compression page', () => {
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
      id: 7, status: 'Pending', originalSize: 2048, resultSize: 0, quality: 40,
      resultContentType: '', url: null, downloadUrl: null,
    })
    vi.mocked(ImageService.compress).mockResolvedValue(pending)

    renderWithProviders(<Upload />)
    await screen.findByText(/No compressed images yet/)

    selectFile(jpeg())
    fireEvent.change(screen.getByLabelText('Quality'), { target: { value: '40' } })
    fireEvent.click(screen.getByRole('button', { name: 'Compress' }))

    await waitFor(() => expect(ImageService.compress).toHaveBeenCalledWith(expect.any(File), 40, expect.any(Function)))
    expect(await screen.findByText('Queued for compression…')).toBeInTheDocument()
    expect(within(screen.getByRole('region', { name: 'Compression history' })).getByText('Queued')).toBeInTheDocument()

    act(() => pushImageUpdate?.(makeImage({ id: 7, originalSize: 2048, resultSize: 512, quality: 40 })))

    expect(await screen.findByRole('heading', { name: 'Done!' })).toBeInTheDocument()
    expect(screen.getByText('Saved 75%')).toBeInTheDocument()
    expect(await screen.findByRole('slider', { name: /Comparison divider/ })).toHaveAttribute('aria-valuenow', '50')

    const history = screen.getByRole('region', { name: 'Compression history' })
    expect(within(history).getByText('photo.jpg')).toBeInTheDocument()
    expect(within(history).getByRole('link', { name: 'Download' })).toHaveAttribute(
      'href',
      '/api/image/1/content?download=true',
    )
  })

  it('shows the upload progress until the server answers', async () => {
    let report: (ratio: number) => void = () => {}
    let finish: (image: ProcessedImage) => void = () => {}
    vi.mocked(ImageService.compress).mockImplementation((_file, _quality, onProgress) => {
      report = onProgress!
      return new Promise((resolve) => (finish = resolve))
    })
    renderWithProviders(<Upload />)
    selectFile(jpeg())
    expect(screen.queryByRole('progressbar')).not.toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'Compress' }))

    const bar = screen.getByRole('progressbar', { name: 'Upload progress' })
    expect(bar).toHaveAttribute('value', '0')

    act(() => report(0.5))
    expect(bar).toHaveAttribute('value', '50')
    expect(screen.getByText('1 KB of 2 KB')).toBeInTheDocument()
    expect(screen.getByText('50%')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Uploading…' })).toBeDisabled()

    act(() => report(1))
    expect(screen.getByRole('button', { name: 'Saving on the server…' })).toBeDisabled()

    await act(async () => finish(makeImage({ id: 7, status: 'Pending', url: null, downloadUrl: null })))
    expect(screen.queryByRole('progressbar')).not.toBeInTheDocument()
  })

  it('shows an error when the server cannot read the image', async () => {
    vi.mocked(ImageService.compress).mockRejectedValue(new ApiError('File is not a supported image', 400))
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
    expect(ImageService.list).toHaveBeenCalledWith('Compress')
  })

  it('has no output format choice', () => {
    renderWithProviders(<Upload />)
    expect(screen.queryByLabelText('Convert to')).not.toBeInTheDocument()
  })

  it('ignores live updates of conversions', async () => {
    renderWithProviders(<Upload />)
    await screen.findByText(/No compressed images yet/)

    act(() => pushImageUpdate?.(makeImage({ id: 11, operation: 'Convert', originalFileName: 'other.png' })))

    expect(screen.queryByText('other.png')).not.toBeInTheDocument()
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
    expect(ImageService.compress).not.toHaveBeenCalled()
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

describe('Conversion page', () => {
  beforeEach(() => {
    vi.mocked(AuthService.me).mockResolvedValue({ username: 'testuser' })
    vi.mocked(ImageService.list).mockResolvedValue([])
  })

  it('loads only conversions and defaults to WebP at quality 90', async () => {
    renderWithProviders(<Convert />)
    expect(screen.getByRole('heading', { name: 'Convert an image' })).toBeInTheDocument()
    expect(screen.getByLabelText('Convert to')).toHaveValue('webp')
    expect(screen.getByLabelText('Quality')).toHaveValue('90')
    expect(await screen.findByText(/No converted images yet/)).toBeInTheDocument()
    expect(ImageService.list).toHaveBeenCalledWith('Convert')
  })

  it('hides quality for lossless formats and sends none', async () => {
    vi.mocked(ImageService.convert).mockResolvedValue(
      makeImage({ id: 3, operation: 'Convert', status: 'Pending', url: null, downloadUrl: null }),
    )
    renderWithProviders(<Convert />)
    selectFile(jpeg())
    fireEvent.change(screen.getByLabelText('Convert to'), { target: { value: 'png' } })

    expect(screen.queryByLabelText('Quality')).not.toBeInTheDocument()
    expect(screen.getByText(/without losing quality/)).toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: 'Convert' }))
    await waitFor(() => expect(ImageService.convert).toHaveBeenCalledWith(expect.any(File), 'png', null, expect.any(Function)))
  })

  it('sends quality for lossy formats', async () => {
    vi.mocked(ImageService.convert).mockResolvedValue(
      makeImage({ id: 3, operation: 'Convert', status: 'Pending', url: null, downloadUrl: null }),
    )
    renderWithProviders(<Convert />)
    selectFile(jpeg())
    fireEvent.change(screen.getByLabelText('Convert to'), { target: { value: 'avif' } })
    fireEvent.change(screen.getByLabelText('Quality'), { target: { value: '60' } })
    fireEvent.click(screen.getByRole('button', { name: 'Convert' }))

    await waitFor(() => expect(ImageService.convert).toHaveBeenCalledWith(expect.any(File), 'avif', 60, expect.any(Function)))
  })

  it('does not convert an image to its own format', async () => {
    renderWithProviders(<Convert />)
    selectFile(jpeg())
    fireEvent.change(screen.getByLabelText('Convert to'), { target: { value: 'jpeg' } })

    expect(screen.getByText('The image is already in JPEG format. Choose another format.')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Convert' })).toBeDisabled()
  })

  it('shows formats and sizes before and after in the history', async () => {
    vi.mocked(ImageService.list).mockResolvedValue([
      makeImage({
        id: 8, operation: 'Convert', originalFileName: 'scan.png', targetFormat: 'webp', quality: null,
        originalContentType: 'image/png', resultContentType: 'image/webp', originalSize: 4096, resultSize: 1024,
      }),
    ])
    renderWithProviders(<Convert />)

    const item = await screen.findByRole('listitem')
    expect(item).toHaveTextContent('PNG 4 KB → WEBP 1 KB')
    expect(item).not.toHaveTextContent('Quality')
  })

  it('shows the conversion result with both formats', async () => {
    vi.mocked(ImageService.convert).mockResolvedValue(
      makeImage({ id: 12, operation: 'Convert', status: 'Pending', url: null, downloadUrl: null }),
    )
    renderWithProviders(<Convert />)
    selectFile(jpeg())
    fireEvent.click(screen.getByRole('button', { name: 'Convert' }))
    expect(await screen.findByText('Queued for conversion…')).toBeInTheDocument()

    act(() => pushImageUpdate?.(makeImage({
      id: 12, operation: 'Convert', targetFormat: 'webp', quality: 90,
      originalContentType: 'image/jpeg', resultContentType: 'image/webp', originalSize: 2048, resultSize: 4096,
    })))

    expect(await screen.findByRole('heading', { name: 'Done!' })).toBeInTheDocument()
    expect(screen.getByText('JPEG → WEBP')).toBeInTheDocument()
    expect(screen.queryByText(/already well optimized/)).not.toBeInTheDocument()
  })

  it('shows a format badge instead of a preview for TIFF results', async () => {
    vi.mocked(ImageService.list).mockResolvedValue([
      makeImage({
        id: 13, operation: 'Convert', originalFileName: 'scan.png', targetFormat: 'tiff', quality: null,
        originalContentType: 'image/png', resultContentType: 'image/tiff',
      }),
    ])
    renderWithProviders(<Convert />)

    const item = await screen.findByRole('listitem')
    expect(within(item).getByText('TIFF')).toBeInTheDocument()
    expect(within(item).queryByRole('button', { name: 'Open scan.png' })).not.toBeInTheDocument()
    expect(within(item).getByRole('link', { name: 'Download' })).toBeInTheDocument()
  })
})
