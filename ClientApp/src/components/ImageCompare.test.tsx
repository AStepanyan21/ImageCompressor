import { fireEvent, render, screen } from '@testing-library/react'
import { describe, it, expect, vi } from 'vitest'
import { ImageCompare } from './ImageCompare'

function renderCompare() {
  render(<ImageCompare beforeSrc="blob:original" afterSrc="/api/image/1/content" beforeLabel="Original" afterLabel="Compressed" />)
  const container = screen.getByTestId('image-compare')
  // jsdom has no layout: pretend the widget is 200px wide starting at x=100.
  vi.spyOn(container, 'getBoundingClientRect').mockReturnValue({
    left: 100, width: 200, top: 0, height: 100, right: 300, bottom: 100, x: 100, y: 0, toJSON: () => ({}),
  } as DOMRect)
  return { container, slider: screen.getByRole('slider'), before: screen.getByAltText('Original') }
}

describe('ImageCompare', () => {
  it('shows original over compressed, split in the middle by default', () => {
    const { slider, before } = renderCompare()
    expect(screen.getByAltText('Compressed')).toHaveAttribute('src', '/api/image/1/content')
    expect(before).toHaveAttribute('src', 'blob:original')
    expect(slider).toHaveAttribute('aria-valuenow', '50')
    expect(before.style.clipPath).toBe('inset(0 50% 0 0)')
  })

  it('moves the divider while dragging with the mouse and stops after release', () => {
    const { container, slider, before } = renderCompare()

    fireEvent.pointerDown(container, { button: 0, clientX: 150, pointerId: 1 })
    expect(slider).toHaveAttribute('aria-valuenow', '25')

    fireEvent.pointerMove(container, { clientX: 250, pointerId: 1 })
    expect(slider).toHaveAttribute('aria-valuenow', '75')
    expect(before.style.clipPath).toBe('inset(0 25% 0 0)')

    // Dragging past the edges is clamped.
    fireEvent.pointerMove(container, { clientX: 1000, pointerId: 1 })
    expect(slider).toHaveAttribute('aria-valuenow', '100')

    fireEvent.pointerUp(container, { pointerId: 1 })
    fireEvent.pointerMove(container, { clientX: 120, pointerId: 1 })
    expect(slider).toHaveAttribute('aria-valuenow', '100')
  })

  it('ignores moves without a pressed pointer', () => {
    const { container, slider } = renderCompare()
    fireEvent.pointerMove(container, { clientX: 120 })
    expect(slider).toHaveAttribute('aria-valuenow', '50')
  })

  it('can be moved with the keyboard', () => {
    const { slider } = renderCompare()
    fireEvent.keyDown(slider, { key: 'ArrowRight' })
    expect(slider).toHaveAttribute('aria-valuenow', '55')
    fireEvent.keyDown(slider, { key: 'ArrowLeft' })
    fireEvent.keyDown(slider, { key: 'ArrowLeft' })
    expect(slider).toHaveAttribute('aria-valuenow', '45')
    fireEvent.keyDown(slider, { key: 'End' })
    expect(slider).toHaveAttribute('aria-valuenow', '100')
    fireEvent.keyDown(slider, { key: 'Home' })
    expect(slider).toHaveAttribute('aria-valuenow', '0')
    fireEvent.keyDown(slider, { key: 'ArrowLeft' })
    expect(slider).toHaveAttribute('aria-valuenow', '0')
  })

  const transformOf = (label: string) => screen.getByAltText(label).style.transform

  it('zooms both images together with the buttons and resets', () => {
    const { before } = renderCompare()
    const zoomOut = screen.getByRole('button', { name: 'Zoom out' })
    expect(zoomOut).toBeDisabled()

    fireEvent.click(screen.getByRole('button', { name: 'Zoom in' }))
    expect(transformOf('Original')).toBe('translate(-25%, -25%) scale(1.5)')
    expect(transformOf('Compressed')).toBe(transformOf('Original'))
    // Zoomed around the center, so the divider in the middle still cuts the image in half.
    expect(before.style.clipPath).toBe('inset(0 50% 0 0)')

    fireEvent.click(screen.getByRole('button', { name: /150%/ }))
    expect(transformOf('Original')).toBe('')
    expect(zoomOut).toBeDisabled()
  })

  it('stops at the maximum zoom', () => {
    renderCompare()
    const zoomIn = screen.getByRole('button', { name: 'Zoom in' })
    for (let i = 0; i < 6; i++) fireEvent.click(zoomIn)
    expect(screen.getByRole('button', { name: /800%/ })).toBeInTheDocument()
    expect(zoomIn).toBeDisabled()
  })

  it('zooms at the double-clicked point and back', () => {
    const { container, before } = renderCompare()
    fireEvent.doubleClick(container, { clientX: 150, clientY: 50 })
    expect(transformOf('Compressed')).toBe('translate(-25%, -50%) scale(2)')
    // The divider stays at 50% of the widget: (50 + 25) / 2 = 37.5% of the image.
    expect(before.style.clipPath).toBe('inset(0 62.5% 0 0)')

    fireEvent.doubleClick(container, { clientX: 150, clientY: 50 })
    expect(transformOf('Compressed')).toBe('')
  })

  it('moves the zoomed image by dragging it, within its edges, and the divider by its handle', () => {
    const { container, slider } = renderCompare()
    fireEvent.doubleClick(container, { clientX: 200, clientY: 50 })

    fireEvent.pointerDown(container, { button: 0, clientX: 200, clientY: 50, pointerId: 1 })
    fireEvent.pointerMove(container, { clientX: 220, clientY: 40, pointerId: 1 })
    expect(transformOf('Original')).toBe('translate(-40%, -60%) scale(2)')
    fireEvent.pointerMove(container, { clientX: 900, clientY: 900, pointerId: 1 })
    expect(transformOf('Original')).toBe('translate(0%, 0%) scale(2)')
    fireEvent.pointerUp(container, { pointerId: 1 })
    expect(slider).toHaveAttribute('aria-valuenow', '50')

    fireEvent.pointerDown(slider, { button: 0, clientX: 200, clientY: 50, pointerId: 1 })
    fireEvent.pointerMove(container, { clientX: 150, clientY: 50, pointerId: 1 })
    expect(slider).toHaveAttribute('aria-valuenow', '25')
    expect(transformOf('Original')).toBe('translate(0%, 0%) scale(2)')
  })

  it('zooms with a two-finger pinch', () => {
    const { container } = renderCompare()
    fireEvent.pointerDown(container, { button: 0, clientX: 180, clientY: 50, pointerId: 1 })
    fireEvent.pointerDown(container, { button: 0, clientX: 220, clientY: 50, pointerId: 2 })
    fireEvent.pointerMove(container, { clientX: 260, clientY: 50, pointerId: 2 })
    expect(transformOf('Original')).toMatch(/scale\(2\)$/)

    // Lifting one finger ends the pinch, and the other one does not move anything.
    fireEvent.pointerUp(container, { pointerId: 2 })
    const transform = transformOf('Original')
    fireEvent.pointerMove(container, { clientX: 100, clientY: 50, pointerId: 1 })
    expect(transformOf('Original')).toBe(transform)
  })

  it('zooms with Ctrl + wheel and leaves a plain wheel to the page', () => {
    const { container } = renderCompare()
    expect(fireEvent.wheel(container, { deltaY: -100, clientX: 200, clientY: 50 })).toBe(true)
    expect(transformOf('Original')).toBe('')

    expect(fireEvent.wheel(container, { deltaY: -100, clientX: 200, clientY: 50, ctrlKey: true })).toBe(false)
    expect(transformOf('Original')).toMatch(/scale\(1\.3/)
  })

  it('zooms and moves the image with the keyboard', () => {
    const { slider } = renderCompare()
    fireEvent.keyDown(slider, { key: '+' })
    fireEvent.keyDown(slider, { key: 'ArrowRight', shiftKey: true })
    expect(transformOf('Original')).toBe('translate(-30%, -25%) scale(1.5)')
    expect(slider).toHaveAttribute('aria-valuenow', '50')

    fireEvent.keyDown(slider, { key: '0' })
    expect(transformOf('Original')).toBe('')
  })
})
