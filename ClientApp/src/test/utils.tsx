import type { ReactElement } from 'react'
import { render } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { AuthProvider } from '../auth/AuthContext'
import { I18nProvider } from '../i18n/I18nContext'
import type { Language } from '../i18n/translations'
import type { ProcessedImage, ProcessedVideo } from '../services/api'

export function renderWithProviders(
  ui: ReactElement,
  { route = '/', language = 'en' }: { route?: string; language?: Language } = {},
) {
  return render(
    <I18nProvider initialLanguage={language}>
      <AuthProvider>
        <MemoryRouter initialEntries={[route]}>{ui}</MemoryRouter>
      </AuthProvider>
    </I18nProvider>,
  )
}

export function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

export function makeImage(overrides: Partial<ProcessedImage> = {}): ProcessedImage {
  return {
    id: 1,
    operation: 'Compress',
    originalFileName: 'photo.jpg',
    status: 'Completed',
    errorMessage: null,
    resultContentType: 'image/jpeg',
    originalContentType: 'image/jpeg',
    originalSize: 2048,
    resultSize: 1024,
    quality: 75,
    targetFormat: null,
    createdAt: '2026-11-27T10:00:00Z',
    processedAt: '2026-11-27T10:00:05Z',
    url: '/api/image/1/content',
    downloadUrl: '/api/image/1/content?download=true',
    originalUrl: '/api/image/1/original',
    originalDownloadUrl: '/api/image/1/original?download=true',
    ...overrides,
  }
}

export function makeVideo(overrides: Partial<ProcessedVideo> = {}): ProcessedVideo {
  return {
    id: 1,
    originalFileName: 'clip.mov',
    status: 'Completed',
    progress: 100,
    errorMessage: null,
    originalContentType: 'video/quicktime',
    resultContentType: 'video/mp4',
    originalSize: 4096,
    resultSize: 1024,
    preset: 'balanced',
    maxResolution: null,
    durationSeconds: 83.4,
    originalWidth: 1920,
    originalHeight: 1080,
    resultWidth: 1920,
    resultHeight: 1080,
    createdAt: '2026-12-23T10:00:00Z',
    processedAt: '2026-12-23T10:05:00Z',
    url: '/api/video/1/content',
    downloadUrl: '/api/video/1/content?download=true',
    originalDownloadUrl: '/api/video/1/original?download=true',
    ...overrides,
  }
}
