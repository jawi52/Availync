import { describe, expect, it, vi, beforeEach, afterEach } from 'vitest';
import { render, screen, waitFor, fireEvent } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import BrandLogo from '../components/BrandLogo.jsx';
import Footer from '../components/Footer.jsx';
import Navbar from '../components/Navbar.jsx';
import DashboardLayout from '../layouts/DashboardLayout.jsx';
import AdminDashboardPage from '../pages/AdminDashboardPage.jsx';
import AdminLoginPage from '../pages/AdminLoginPage.jsx';
import CustomerDashboardPage from '../pages/CustomerDashboardPage.jsx';
import LandingPage from '../pages/LandingPage.jsx';
import LegalPages from '../pages/LegalPages.jsx';
import ProviderDashboardPage from '../pages/ProviderDashboardPage.jsx';
import { AuthProvider, useAuth } from '../context/AuthContext.jsx';
import { CookieConsentProvider } from '../context/CookieConsentContext.jsx';
import { RealtimeProvider } from '../context/RealtimeContext.jsx';
import { findNearestCityArea } from '../data/pakistanLocations.js';
import { api, clearCsrfToken } from '../services/apiClient.js';
import { mergeAreaLists, mergeCityLists } from '../utils/usePakistanLocations.js';

vi.mock('../context/RealtimeContext.jsx', () => ({
  RealtimeProvider: ({ children }) => children,
  useRealtime: () => ({
    unreadNotifications: 0,
    unreadMessages: 0,
    subscribeNotifications: () => () => {},
    subscribeMessages: () => () => {},
    subscribeReadReceipts: () => () => {},
    subscribeConversationCleared: () => () => {},
    refreshUnreadCounts: vi.fn(),
    setUnreadNotifications: vi.fn(),
  }),
}));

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
        if (String(url).includes('/api/auth/session')) {
          return new Response(JSON.stringify({ authenticated: true, user: mockUser }), {
            status: 200,
            headers: { 'content-type': 'application/json' },
          });
        }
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

  it('BrandLogo inverted does NOT apply invert filter to favicon symbol', () => {
    const { container } = render(<BrandLogo inverted />);
    const imgs = container.querySelectorAll('img');
    expect(imgs[0].style.filter || '').toBe('');
    expect(imgs[1].style.filter).toContain('invert(1)');
  });

  it('Footer does NOT expose a public Admin Portal link', () => {
    const { container } = render(
      <MemoryRouter>
        <CookieConsentProvider>
          <Footer />
        </CookieConsentProvider>
      </MemoryRouter>
    );
    expect(screen.queryByRole('link', { name: /admin portal/i })).not.toBeInTheDocument();
    expect(container.querySelector('a[href="/admin/login"]')).toBeNull();
  });

  it('mergeCityLists and mergeAreaLists combine API and static coverage without dropping static areas', () => {
    const cities = mergeCityLists(['Lahore', 'Karachi'], ['Multan', 'lahore']);
    expect(cities).toEqual(['Karachi', 'Lahore', 'Multan']);

    const areas = mergeAreaLists(
      [
        { name: 'Gulberg', latitude: 31.518, longitude: 74.351 },
        { name: 'Model Town', latitude: 31.4833, longitude: 74.3167 },
      ],
      [
        { name: 'gulberg', latitude: 31.52, longitude: 74.36 },
        { name: 'Bahria Town', latitude: 31.3686, longitude: 74.1819 },
      ]
    );
    expect(areas.map((a) => a.name)).toEqual(['Bahria Town', 'Gulberg', 'Model Town']);
    expect(areas.find((a) => a.name === 'Gulberg').latitude).toBe(31.52);
  });

  it('AdminLoginPage clarifies authenticator-app TOTP MFA is not sent by email', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url) => {
        if (String(url).includes('/api/auth/me')) {
          return new Response(null, { status: 401 });
        }
        if (String(url).includes('/api/auth/csrf')) {
          return new Response(JSON.stringify({ requestToken: 'tok-admin' }), {
            status: 200,
            headers: { 'content-type': 'application/json' },
          });
        }
        if (String(url).includes('/api/admin/auth/login')) {
          return new Response(JSON.stringify({ status: 'mfa_required', mfaEnrolled: true }), {
            status: 200,
            headers: { 'content-type': 'application/json' },
          });
        }
        return new Response(null, { status: 204 });
      })
    );

    render(
      <MemoryRouter>
        <AuthProvider>
          <AdminLoginPage />
        </AuthProvider>
      </MemoryRouter>
    );

    fireEvent.change(await screen.findByLabelText(/administrator email/i), { target: { value: 'admin@availync.app' } });
    fireEvent.change(screen.getByLabelText(/password/i), { target: { value: 'Secret#1234' } });
    fireEvent.click(screen.getByRole('button', { name: /continue to mfa/i }));

    await waitFor(() => {
      expect(screen.getByText(/not sent by email/i)).toBeInTheDocument();
    });
    expect(screen.getByText(/authenticator app required/i)).toBeInTheDocument();
  });

  it('AdminLoginPage renders QR code enrollment screen with manual key and account email', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url, opts) => {
        if (String(url).includes('/api/auth/me')) {
          return new Response(null, { status: 401 });
        }
        if (String(url).includes('/api/auth/csrf')) {
          return new Response(JSON.stringify({ requestToken: 'tok-setup' }), {
            status: 200,
            headers: { 'content-type': 'application/json' },
          });
        }
        if (String(url).includes('/api/admin/auth/login')) {
          return new Response(JSON.stringify({ status: 'mfa_setup_required', mfaEnrolled: false, setupToken: 'setup-tok' }), {
            status: 200,
            headers: { 'content-type': 'application/json' },
          });
        }
        if (String(url).includes('/api/admin/auth/mfa/setup')) {
          const parsedBody = opts?.body ? JSON.parse(opts.body) : {};
          if (!parsedBody.setupToken) {
            return new Response(
              JSON.stringify({ error: 'setup_token_required' }),
              { status: 401, headers: { 'content-type': 'application/json' } }
            );
          }
          return new Response(
            JSON.stringify({
              accountEmail: 'uzairumar.1029@gmail.com',
              issuer: 'Availync',
              sharedKey: 'jbsw y3dp ehpk 3pxp',
              authenticatorUri: 'otpauth://totp/Availync:uzairumar.1029%40gmail.com?secret=JBSWY3DPEHPK3PXP&issuer=Availync&algorithm=SHA1&digits=6&period=30',
              qrCodeDataUrl: 'data:image/png;base64,iVBORw0KGgo=',
            }),
            { status: 200, headers: { 'content-type': 'application/json' } }
          );
        }
        return new Response(null, { status: 204 });
      })
    );

    render(
      <MemoryRouter>
        <AuthProvider>
          <AdminLoginPage />
        </AuthProvider>
      </MemoryRouter>
    );

    fireEvent.change(await screen.findByLabelText(/administrator email/i), { target: { value: 'uzairumar.1029@gmail.com' } });
    fireEvent.change(screen.getByLabelText(/password/i), { target: { value: 'Secret#1234' } });
    fireEvent.click(screen.getByRole('button', { name: /continue to mfa/i }));

    expect(await screen.findByText(/secure your administrator account/i)).toBeInTheDocument();
    expect(screen.getByAltText(/scan this qr code/i)).toHaveAttribute('src', 'data:image/png;base64,iVBORw0KGgo=');
    expect(screen.getByText('uzairumar.1029@gmail.com')).toBeInTheDocument();
    expect(screen.getByText('jbsw y3dp ehpk 3pxp')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /show qr code again/i })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /verify and continue/i })).toBeDisabled();
  });

  it('LegalPages renders all 11 policy links with light-surface .av-legal-nav-item class', () => {
    const { container } = render(
      <MemoryRouter initialEntries={['/legal/terms']}>
        <CookieConsentProvider>
          <LegalPages />
        </CookieConsentProvider>
      </MemoryRouter>
    );
    const legalLinks = container.querySelectorAll('.av-legal-nav-item');
    expect(legalLinks.length).toBe(11);
    expect(container.querySelectorAll('.av-sidebar-item').length).toBe(0);
  });

  it('LandingPage Find a service rejects full NLP sentences and offers switch to Describe your problem', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url) => {
        if (String(url).includes('/api/catalogue/categories')) {
          return new Response(
            JSON.stringify([
              { id: 1, name: 'Electrician' },
              { id: 2, name: 'Plumber' },
              { id: 3, name: 'AC & Appliances' },
            ]),
            { status: 200, headers: { 'content-type': 'application/json' } }
          );
        }
        return new Response(JSON.stringify({ suggestions: [] }), {
          status: 200,
          headers: { 'content-type': 'application/json' },
        });
      })
    );

    render(
      <MemoryRouter>
        <LandingPage />
      </MemoryRouter>
    );

    const input = await screen.findByPlaceholderText(/electrician, plumber/i);
    fireEvent.change(input, { target: { value: 'My AC is not cooling tomorrow 3 bje chahiye' } });
    fireEvent.click(screen.getByRole('button', { name: /search/i }));

    expect(await screen.findByRole('alert')).toHaveTextContent(/category only/i);
    const switchBtn = screen.getByRole('button', { name: /switch to describe your problem/i });
    fireEvent.click(switchBtn);

    expect(screen.getByRole('tab', { name: /describe your problem/i })).toHaveAttribute('aria-selected', 'true');
    expect(screen.getByLabelText(/describe your problem/i)).toHaveValue('My AC is not cooling tomorrow 3 bje chahiye');
  });

  it('DashboardLayout and Navbar scope messages and notifications links to active customer/provider mode', async () => {
    const dualUser = { id: 42, displayName: 'Dual User', roles: ['Customer', 'Provider'], hasProviderProfile: true };
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url) => {
        if (String(url).includes('/api/auth/session')) {
          return new Response(JSON.stringify({ authenticated: true, user: dualUser }), {
            status: 200,
            headers: { 'content-type': 'application/json' },
          });
        }
        if (String(url).includes('/api/auth/me')) {
          return new Response(JSON.stringify(dualUser), {
            status: 200,
            headers: { 'content-type': 'application/json' },
          });
        }
        return new Response(JSON.stringify({ unreadCount: 0, count: 0 }), {
          status: 200,
          headers: { 'content-type': 'application/json' },
        });
      })
    );

    const customerView = render(
      <MemoryRouter initialEntries={['/customer/dashboard']}>
        <AuthProvider>
          <RealtimeProvider>
            <DashboardLayout mode="customer">
              <div>Customer content</div>
            </DashboardLayout>
          </RealtimeProvider>
        </AuthProvider>
      </MemoryRouter>
    );

    await waitFor(() => expect(screen.getByText('Customer content')).toBeInTheDocument());
    expect(customerView.container.querySelector('aside a[href="/customer/messages"]')).not.toBeNull();
    expect(customerView.container.querySelector('aside a[href="/customer/notifications"]')).not.toBeNull();
    expect(customerView.container.querySelector('aside a[href="/provider/messages"]')).toBeNull();
    expect(customerView.container.querySelector('header a[href="/customer/messages"]')).not.toBeNull();
    expect(customerView.container.querySelector('header a[href="/customer/notifications"]')).not.toBeNull();
    customerView.unmount();

    localStorage.setItem('availync_active_mode:42', 'provider');
    const providerView = render(
      <MemoryRouter initialEntries={['/provider/dashboard']}>
        <AuthProvider>
          <RealtimeProvider>
            <Navbar />
            <DashboardLayout mode="provider">
              <div>Provider content</div>
            </DashboardLayout>
          </RealtimeProvider>
        </AuthProvider>
      </MemoryRouter>
    );

    await waitFor(() => expect(screen.getByText('Provider content')).toBeInTheDocument());
    expect(providerView.container.querySelector('aside a[href="/provider/messages"]')).not.toBeNull();
    expect(providerView.container.querySelector('aside a[href="/provider/notifications"]')).not.toBeNull();
    expect(providerView.container.querySelector('aside a[href="/customer/messages"]')).toBeNull();
    expect(providerView.container.querySelector('.av-navbar a[href="/provider/messages"]')).not.toBeNull();
    expect(providerView.container.querySelector('.av-navbar a[href="/provider/notifications"]')).not.toBeNull();
  });

  it('ProviderDashboardPage incoming requests wrap long unbroken customer messages cleanly', async () => {
    const unbroken = 'a'.repeat(160);
    const fetchMock = vi.fn(async (url) => {
      const u = String(url);
      if (u.includes('/api/auth/session')) {
        return new Response(
          JSON.stringify({ authenticated: true, user: { id: 6, displayName: 'Pro', roles: ['Customer', 'Provider'], hasProviderProfile: true } }),
          { status: 200, headers: { 'content-type': 'application/json' } }
        );
      }
      if (u.includes('/api/provider/profile')) {
        return new Response(JSON.stringify({ providerUserId: 6, profileStatus: 'Active' }), { status: 200, headers: { 'content-type': 'application/json' } });
      }
      if (u.includes('/api/marketplace/requests/inbox') || u.includes('/api/requests/inbox')) {
        return new Response(
          JSON.stringify({ items: [{ requestId: 99, description: unbroken, locationLabel: 'Gulberg_Lahore_' + 'x'.repeat(80), status: 'Open', scheduledStartUtc: '2026-12-28T10:00:00Z' }] }),
          { status: 200, headers: { 'content-type': 'application/json' } }
        );
      }
      return new Response(JSON.stringify({ items: [] }), { status: 200, headers: { 'content-type': 'application/json' } });
    });
    vi.stubGlobal('fetch', fetchMock);

    const { container } = render(
      <MemoryRouter initialEntries={['/provider/requests']}>
        <AuthProvider>
          <RealtimeProvider>
            <ProviderDashboardPage initialTab="requests" />
          </RealtimeProvider>
        </AuthProvider>
      </MemoryRouter>
    );

    const descEl = await screen.findByText(unbroken);
    expect(descEl.className).toContain('av-wrap-anywhere');
    expect(container.querySelector('.av-tag.flex-shrink-0')).not.toBeNull();
  });

  it('ProviderDashboardPage hides Send Final Job Offer once final job is completed', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url) => {
        const u = String(url);
        if (u.includes('/api/auth/session')) {
          return new Response(
            JSON.stringify({ authenticated: true, user: { id: 6, displayName: 'Pro', roles: ['Customer', 'Provider'], hasProviderProfile: true } }),
            { status: 200, headers: { 'content-type': 'application/json' } }
          );
        }
        if (u.includes('/api/provider/profile')) {
          return new Response(JSON.stringify({ providerUserId: 6, profileStatus: 'Active' }), { status: 200, headers: { 'content-type': 'application/json' } });
        }
        if (u.includes('/api/inspections')) {
          return new Response(
            JSON.stringify({
              items: [{
                inspectionId: 12,
                requestId: 34,
                providerUserId: 6,
                customerUserId: 2,
                customerName: 'Ali',
                categoryName: 'Plumber',
                status: 'Completed',
                feeAmount: 800,
                proposedStartUtc: '2026-12-28T10:00:00Z',
                scopeDescription: 'Leak check',
                hasLiveFinalOffer: true,
                requestStatus: 'Accepted',
                jobId: 77,
                jobStatus: 'Completed',
                canSendFinalOffer: false,
              }],
            }),
            { status: 200, headers: { 'content-type': 'application/json' } }
          );
        }
        if (u.includes('/api/requests/inbox') || u.includes('/api/marketplace/requests/inbox')) {
          return new Response(
            JSON.stringify({
              items: [{
                requestId: 34,
                description: 'Pipe leak fix',
                locationLabel: 'Gulberg',
                status: 'Accepted',
                completedInspectionId: 12,
                activeOfferId: null,
                jobId: 77,
                jobStatus: 'Completed',
              }],
            }),
            { status: 200, headers: { 'content-type': 'application/json' } }
          );
        }
        return new Response(JSON.stringify({ items: [] }), { status: 200, headers: { 'content-type': 'application/json' } });
      })
    );

    render(
      <MemoryRouter initialEntries={['/provider/dashboard']}>
        <AuthProvider>
          <RealtimeProvider>
            <ProviderDashboardPage initialTab="overview" />
          </RealtimeProvider>
        </AuthProvider>
      </MemoryRouter>
    );

    expect((await screen.findAllByText('Final job completed')).length).toBeGreaterThanOrEqual(1);
    expect(screen.queryByRole('button', { name: /send final job offer/i })).toBeNull();
  });

  it('CustomerDashboardPage portals review modal to body, scrolls top on submit, and wraps Top Categories', async () => {
    const scrollSpy = vi.fn();
    window.scrollTo = scrollSpy;
    const longCat = 'SuperLongUnbrokenHomeMaintenanceCategoryName';

    vi.stubGlobal(
      'fetch',
      vi.fn(async (url, opts) => {
        const u = String(url);
        if (u.includes('/api/auth/session')) {
          return new Response(
            JSON.stringify({ authenticated: true, user: { id: 2, displayName: 'Sara', roles: ['Customer'], hasProviderProfile: false } }),
            { status: 200, headers: { 'content-type': 'application/json' } }
          );
        }
        if (u.includes('/api/auth/csrf')) {
          return new Response(JSON.stringify({ requestToken: 'tok-rev' }), { status: 200, headers: { 'content-type': 'application/json' } });
        }
        if (u.includes('/api/jobs/91/review') || (u.includes('/api/reviews') && opts?.method === 'POST')) {
          return new Response(JSON.stringify({ reviewId: 5 }), { status: 201, headers: { 'content-type': 'application/json' } });
        }
        if (u.includes('/api/jobs')) {
          return new Response(
            JSON.stringify({
              items: [{
                jobId: 91,
                customerUserId: 2,
                providerUserId: 6,
                providerName: 'Usman',
                categoryName: longCat,
                status: 'Completed',
                agreedPrice: 12500,
                completedAtUtc: new Date().toISOString(),
                hasReview: false,
              }],
            }),
            { status: 200, headers: { 'content-type': 'application/json' } }
          );
        }
        if (u.includes('/api/requests')) {
          return new Response(JSON.stringify({ items: [] }), { status: 200, headers: { 'content-type': 'application/json' } });
        }
        return new Response(JSON.stringify({ items: [] }), { status: 200, headers: { 'content-type': 'application/json' } });
      })
    );

    render(
      <MemoryRouter initialEntries={['/customer/dashboard']}>
        <AuthProvider>
          <RealtimeProvider>
            <CustomerDashboardPage initialTab="overview" />
          </RealtimeProvider>
        </AuthProvider>
      </MemoryRouter>
    );

    const catEl = await screen.findByText(longCat);
    expect(catEl.className).toContain('av-wrap-anywhere');

    const reviewBtn = screen.getByRole('button', { name: /write a review/i });
    fireEvent.click(reviewBtn);

    const backdrop = await screen.findByTestId('review-modal-backdrop');
    expect(backdrop.parentElement).toBe(document.body);

    fireEvent.click(screen.getByRole('button', { name: /submit review/i }));
    expect(await screen.findByTestId('review-confirmation-banner')).toHaveTextContent(/review submitted/i);
    expect(scrollSpy).toHaveBeenCalledWith({ top: 0, behavior: 'smooth' });
  });

  it('AdminDashboardPage Indexed Pros button opens live indexed professionals panel', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url) => {
        const u = String(url);
        if (u.includes('/api/search/engine/health')) {
          return new Response(JSON.stringify({ ready: true, activeProviderCount: 1, categoryCount: 2, skillCount: 4 }), {
            status: 200,
            headers: { 'content-type': 'application/json' },
          });
        }
        if (u.includes('/api/search/engine/indexed-providers')) {
          return new Response(
            JSON.stringify({
              ready: true,
              activeProviderCount: 1,
              categoryCount: 2,
              skillCount: 4,
              providers: [{
                providerId: 17,
                name: 'Kamran Electrician',
                rating: 4.8,
                reviewCount: 9,
                completedJobs: 12,
                serviceRadiusKm: 15,
                latitude: 31.5204,
                longitude: 74.3587,
                categoryNames: ['Electrician'],
                skillCount: 3,
              }],
            }),
            { status: 200, headers: { 'content-type': 'application/json' } }
          );
        }
        if (u.includes('/api/dashboard/admin') || u.includes('/api/marketplace/dashboard/admin')) {
          return new Response(JSON.stringify({ totalUsers: 5, activeProviders: 1, totalJobs: 12, completedJobs: 10, hiddenReviews: 0 }), {
            status: 200,
            headers: { 'content-type': 'application/json' },
          });
        }
        return new Response(JSON.stringify({ items: [], totalCount: 0 }), { status: 200, headers: { 'content-type': 'application/json' } });
      })
    );

    render(
      <MemoryRouter initialEntries={['/admin']}>
        <AuthProvider>
          <RealtimeProvider>
            <AdminDashboardPage initialTab="overview" />
          </RealtimeProvider>
        </AuthProvider>
      </MemoryRouter>
    );

    const indexedBtn = await screen.findByRole('button', { name: /view indexed professionals/i });
    fireEvent.click(indexedBtn);

    expect(await screen.findByTestId('indexed-pros-panel')).toBeInTheDocument();
    expect(await screen.findByText('Kamran Electrician')).toBeInTheDocument();
  });
});

// Unit-tests branding, location helpers, CSRF retry behavior, workspace mode persistence, QR UI, and role-scoped links.
