import { describe, expect, it, vi, beforeEach, afterEach } from 'vitest';
import { render, screen, waitFor, fireEvent } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import BrandLogo from '../components/BrandLogo.jsx';
import { AuthProvider, useAuth } from '../context/AuthContext.jsx';
import { findNearestCityArea } from '../data/pakistanLocations.js';
import { api, clearCsrfToken } from '../services/apiClient.js';

describe('Core Availync Repairs', () => {
  beforeEach(() => {
    localStorage.clear();
    clearCsrfToken();
    vi.restoreAllMocks();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('BrandLogo renders both symbol and wordmark', () => {
    const { container } = render(<BrandLogo />);
    const imgs = container.querySelectorAll('img');
    expect(imgs.length).toBe(2);
    expect(imgs[0].getAttribute('src')).toBe('/favicon.png');
    expect(imgs[1].getAttribute('src')).toBe('/logo.png');
  });

  it('findNearestCityArea resolves Pakistan coordinates accurately and rejects out-of-coverage', () => {
    const gulberg = findNearestCityArea(31.518, 74.351);
    expect(gulberg).not.toBeNull();
    expect(gulberg.city).toBe('Lahore');
    expect(gulberg.area).toBe('Gulberg');

    const clifton = findNearestCityArea(24.8138, 67.0299);
    expect(clifton).not.toBeNull();
    expect(clifton.city).toBe('Karachi');

    expect(findNearestCityArea(51.5074, -0.1278)).toBeNull(); // London
    expect(findNearestCityArea(NaN, 74.3)).toBeNull();
  });

  it('apiClient does NOT retry normal 400 validation or invalid OTP errors', async () => {
    const fetchMock = vi.fn(async (url) => {
      if (String(url).includes('/api/auth/csrf')) {
        return new Response(JSON.stringify({ requestToken: 'tok-1' }), {
          status: 200,
          headers: { 'content-type': 'application/json' },
        });
      }
      return new Response(JSON.stringify({ message: 'Invalid verification code.' }), {
        status: 400,
        headers: { 'content-type': 'application/json' },
      });
    });
    vi.stubGlobal('fetch', fetchMock);

    await expect(api.post('/api/auth/verify-otp', { code: '000000' })).rejects.toThrow(
      'Invalid verification code.'
    );

    const otpCalls = fetchMock.mock.calls.filter(([url]) => String(url).includes('/api/auth/verify-otp'));
    expect(otpCalls.length).toBe(1);
  });

  it('apiClient retries once when 400 response is a genuine antiforgery failure', async () => {
    let attempts = 0;
    const fetchMock = vi.fn(async (url) => {
      if (String(url).includes('/api/auth/csrf')) {
        return new Response(JSON.stringify({ requestToken: `tok-${attempts + 1}` }), {
          status: 200,
          headers: { 'content-type': 'application/json' },
        });
      }
      attempts += 1;
      if (attempts === 1) {
        return new Response(JSON.stringify({ title: 'Antiforgery validation failed' }), {
          status: 400,
          headers: { 'content-type': 'application/problem+json' },
        });
      }
      return new Response(JSON.stringify({ ok: true }), {
        status: 200,
        headers: { 'content-type': 'application/json' },
      });
    });
    vi.stubGlobal('fetch', fetchMock);

    const res = await api.post('/api/requests', { test: true });
    expect(res).toEqual({ ok: true });
    expect(attempts).toBe(2);
  });

  it('AuthContext persists provider mode across remounts and blocks unauthorized tampering', async () => {
    let mockUser = { id: 42, displayName: 'Dual User', roles: ['Customer', 'Provider'], hasProviderProfile: true };
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url) => {
        if (String(url).includes('/api/auth/me')) {
          return new Response(JSON.stringify(mockUser), {
            status: 200,
            headers: { 'content-type': 'application/json' },
          });
        }
        return new Response(null, { status: 204 });
      })
    );

    function Probe() {
      const { activeMode, setActiveMode, loading } = useAuth();
      if (loading) return <div>loading</div>;
      return (
        <div>
          <span data-testid="mode">{activeMode}</span>
          <button type="button" onClick={() => setActiveMode('provider')}>
            to-provider
          </button>
          <button type="button" onClick={() => setActiveMode('customer')}>
            to-customer
          </button>
        </div>
      );
    }

    const { unmount } = render(
      <MemoryRouter>
        <AuthProvider>
          <Probe />
        </AuthProvider>
      </MemoryRouter>
    );

    await waitFor(() => expect(screen.getByTestId('mode')).toHaveTextContent('customer'));
    fireEvent.click(screen.getByText('to-provider'));
    expect(screen.getByTestId('mode')).toHaveTextContent('provider');
    unmount();

    // Remount simulates browser refresh — provider mode must persist
    const view2 = render(
      <MemoryRouter>
        <AuthProvider>
          <Probe />
        </AuthProvider>
      </MemoryRouter>
    );
    await waitFor(() => expect(screen.getByTestId('mode')).toHaveTextContent('provider'));
    view2.unmount();

    // Customer-only user tampering with localStorage must stay in customer mode
    mockUser = { id: 99, displayName: 'Customer Only', roles: ['Customer'], hasProviderProfile: false };
    localStorage.setItem('availync_active_mode:99', 'provider');
    render(
      <MemoryRouter>
        <AuthProvider>
          <Probe />
        </AuthProvider>
      </MemoryRouter>
    );
    await waitFor(() => expect(screen.getByTestId('mode')).toHaveTextContent('customer'));
  });
});
