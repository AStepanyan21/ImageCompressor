import { fireEvent, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { ProfileMenu } from './ProfileMenu'
import { renderWithProviders } from '../test/utils'

vi.mock('../services/api', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../services/api')>()),
  AuthService: { me: vi.fn().mockResolvedValue({ username: 'testuser' }) },
}))

const profileButton = () => screen.getByRole('button', { name: 'testuser' })
const logoutButton = () => screen.queryByRole('button', { name: /Log out|Выйти/ })

function open(onLogout = vi.fn()) {
  renderWithProviders(<ProfileMenu username="testuser" onLogout={onLogout} />)
  expect(logoutButton()).not.toBeInTheDocument()
  fireEvent.click(profileButton())
  expect(profileButton()).toHaveAttribute('aria-expanded', 'true')
  return onLogout
}

describe('ProfileMenu', () => {
  afterEach(() => localStorage.clear())

  it('changes the language and stays open', () => {
    open()
    fireEvent.click(screen.getByRole('button', { name: 'RU' }))
    expect(screen.getByText('Язык')).toBeInTheDocument()
    expect(logoutButton()).toHaveTextContent('Выйти')
  })

  it('logs out', () => {
    const onLogout = open()
    fireEvent.click(logoutButton()!)
    expect(onLogout).toHaveBeenCalledOnce()
  })

  it('closes on a second click, an outside click and Escape', () => {
    open()
    fireEvent.click(profileButton())
    expect(logoutButton()).not.toBeInTheDocument()

    fireEvent.click(profileButton())
    fireEvent.pointerDown(document.body)
    expect(logoutButton()).not.toBeInTheDocument()

    fireEvent.click(profileButton())
    fireEvent.keyDown(logoutButton()!, { key: 'Escape' })
    expect(logoutButton()).not.toBeInTheDocument()
    expect(profileButton()).toHaveFocus()
  })
})
