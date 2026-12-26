import { lazy, Suspense, useEffect, useLayoutEffect } from 'react';
import { BrowserRouter, Navigate, Route, Routes, useLocation, useNavigate, useNavigationType, useSearchParams } from 'react-router-dom';
import { AuthProvider, useAuth } from './context/AuthContext.jsx';
import { CookieConsentProvider } from './context/CookieConsentContext.jsx';
import { RealtimeProvider } from './context/RealtimeContext.jsx';
import CookieConsentBanner from './components/CookieConsentBanner.jsx';
import AvailyncAssistantWidget from './components/AvailyncAssistantWidget.jsx';
import MotionController from './components/MotionController.jsx';
import RouteSeoManager from './components/RouteSeoManager.jsx';
import DashboardLayout from './layouts/DashboardLayout.jsx';
import PublicLayout from './layouts/PublicLayout.jsx';
import LandingPage from './pages/LandingPage.jsx';
import { LoadingState } from './components/StateBanner.jsx';

const AdminAiPage = lazy(() => import('./pages/AdminAiPage.jsx'));
const AdminAnnouncementsPage = lazy(() => import('./pages/AdminAnnouncementsPage.jsx'));
const AdminDashboardPage = lazy(() => import('./pages/AdminDashboardPage.jsx'));
const AdminLoginPage = lazy(() => import('./pages/AdminLoginPage.jsx'));
const AdminUsersPage = lazy(() => import('./pages/AdminUsersPage.jsx'));
const AccountSecurityPage = lazy(() => import('./pages/AccountSecurityPage.jsx'));
const ForgotPasswordPage = lazy(() => import('./pages/AuthActionsPage.jsx').then((m) => ({ default: m.ForgotPasswordPage })));
const ResetPasswordPage = lazy(() => import('./pages/AuthActionsPage.jsx').then((m) => ({ default: m.ResetPasswordPage })));
const VerifyEmailPage = lazy(() => import('./pages/AuthActionsPage.jsx').then((m) => ({ default: m.VerifyEmailPage })));
const CustomerDashboardPage = lazy(() => import('./pages/CustomerDashboardPage.jsx'));
const CustomerOnboardingPage = lazy(() => import('./pages/CustomerOnboardingPage.jsx'));
const ForbiddenPage = lazy(() => import('./pages/ErrorPages.jsx').then((m) => ({ default: m.ForbiddenPage })));
const NotFoundPage = lazy(() => import('./pages/ErrorPages.jsx').then((m) => ({ default: m.NotFoundPage })));
const OfflinePage = lazy(() => import('./pages/ErrorPages.jsx').then((m) => ({ default: m.OfflinePage })));
const ServerErrorPage = lazy(() => import('./pages/ErrorPages.jsx').then((m) => ({ default: m.ServerErrorPage })));
const ServiceUnavailablePage = lazy(() => import('./pages/ErrorPages.jsx').then((m) => ({ default: m.ServiceUnavailablePage })));
const ExplorePage = lazy(() => import('./pages/ExplorePage.jsx'));
const LegalPages = lazy(() => import('./pages/LegalPages.jsx'));
const LoginPage = lazy(() => import('./pages/LoginPage.jsx'));
const MessagesPage = lazy(() => import('./pages/MessagesPage.jsx'));
const NotificationsPage = lazy(() => import('./pages/NotificationsPage.jsx'));
const ProviderAvailabilityPage = lazy(() => import('./pages/ProviderAvailabilityPage.jsx'));
const ProviderDashboardPage = lazy(() => import('./pages/ProviderDashboardPage.jsx'));
const ProviderListingsPage = lazy(() => import('./pages/ProviderManagePages.jsx').then((m) => ({ default: m.ProviderListingsPage })));
const ProviderPortfolioPage = lazy(() => import('./pages/ProviderManagePages.jsx').then((m) => ({ default: m.ProviderPortfolioPage })));
const ProviderOnboardingPage = lazy(() => import('./pages/ProviderOnboardingPage.jsx'));
const ProviderProfilePage = lazy(() => import('./pages/ProviderProfilePage.jsx'));
const RegisterPage = lazy(() => import('./pages/RegisterPage.jsx'));
const SearchResultsPage = lazy(() => import('./pages/SearchResultsPage.jsx'));
const TeamBuilderPage = lazy(() => import('./pages/TeamBuilderPage.jsx'));

function RequireAuth({ children }) {
  const { isAuthenticated, loading } = useAuth();
  if (loading) {
    return (
      <div className="container py-5">
        <LoadingState message="Checking session..." />
      </div>
    );
  }
  if (!isAuthenticated) {
    return <Navigate to="/login" replace />;
  }
  return children;
}

function RequireAdmin({ children }) {
  const { isAuthenticated, isAdmin, loading } = useAuth();
  if (loading) {
    return (
      <div className="container py-5">
        <LoadingState message="Checking admin session..." />
      </div>
    );
  }
  if (!isAuthenticated) {
    return <Navigate to="/admin/login" replace />;
  }
  if (!isAdmin) {
    return <Navigate to="/403" replace />;
  }
  return children;
}

function RequireNonAdmin({ children, allowAnonymous = false }) {
  const { isAuthenticated, isAdmin, loading } = useAuth();
  if (loading) {
    return (
      <div className="container py-5">
        <LoadingState message="Checking session..." />
      </div>
    );
  }
  if (!isAuthenticated) {
    return allowAnonymous ? children : <Navigate to="/login" replace />;
  }
  if (isAdmin) {
    return <Navigate to="/403" replace />;
  }
  return children;
}

function RequireProvider({ children }) {
  const { isAuthenticated, isAdmin, hasProviderProfile, loading } = useAuth();
  if (loading) {
    return (
      <div className="container py-5">
        <LoadingState message="Checking provider session..." />
      </div>
    );
  }
  if (!isAuthenticated) {
    return <Navigate to="/login" replace />;
  }
  if (isAdmin) {
    return <Navigate to="/403" replace />;
  }
  if (!hasProviderProfile) {
    return <Navigate to="/provider/onboarding" replace />;
  }
  return children;
}

function ScrollToTop() {
  const { pathname, search, hash, key } = useLocation();
  const navigationType = useNavigationType();

  useLayoutEffect(() => {
    if (hash) {
      const target = document.getElementById(hash.slice(1));
      if (target) {
        target.scrollIntoView({ behavior: 'smooth' });
        return undefined;
      }
    }

    if (navigationType === 'POP') {
      return undefined;
    }

    const resetScroll = () => {
      document.documentElement.scrollTop = 0;
      document.body.scrollTop = 0;
      try {
        window.scrollTo({ top: 0, left: 0, behavior: 'instant' });
      } catch {
        window.scrollTo(0, 0);
      }
    };

    resetScroll();
    const rafId = window.requestAnimationFrame(resetScroll);
    return () => window.cancelAnimationFrame(rafId);
  }, [pathname, search, hash, key, navigationType]);

  return null;
}

function AuthCallbackPage() {
  const { refreshUser, setActiveMode } = useAuth();
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();
  const status = searchParams.get('status');

  useEffect(() => {
    if (status !== 'success') {
      navigate(`/login${status ? `?status=${encodeURIComponent(status)}` : ''}`, { replace: true });
      return;
    }
    refreshUser().then((me) => {
      if (!me) {
        navigate('/login?status=google_auth_failed', { replace: true });
        return;
      }
      const roles = me.roles || [];
      if (roles.some((r) => r.toLowerCase() === 'admin')) {
        navigate('/admin', { replace: true });
      } else if (me.hasProviderProfile) {
        setActiveMode('provider');
        navigate('/provider/dashboard', { replace: true });
      } else {
        setActiveMode('customer');
        navigate('/customer/dashboard', { replace: true });
      }
    });
  }, [status, refreshUser, setActiveMode, navigate]);

  return (
    <div className="container py-5">
      <LoadingState message="Completing Google sign-in..." />
    </div>
  );
}

function ActiveDashboardShell({ children }) {
  const { isAdmin, hasProviderProfile, activeMode } = useAuth();
  const mode = isAdmin ? 'admin' : hasProviderProfile && activeMode === 'provider' ? 'provider' : 'customer';
  return <DashboardLayout mode={mode}>{children}</DashboardLayout>;
}

export default function App() {
  return (
    <CookieConsentProvider>
      <AuthProvider>
        <RealtimeProvider>
          <BrowserRouter>
            <ScrollToTop />
            <RouteSeoManager />
            <MotionController />
            <CookieConsentBanner />
            <AvailyncAssistantWidget />
            <Suspense fallback={<div className="container py-5"><LoadingState message="Loading page..." /></div>}>
            <Routes>

          <Route
            path="/"
            element={
              <PublicLayout>
                <LandingPage />
              </PublicLayout>
            }
          />
          <Route
            path="/explore"
            element={
              <PublicLayout>
                <ExplorePage />
              </PublicLayout>
            }
          />
          <Route
            path="/search"
            element={
              <PublicLayout>
                <SearchResultsPage />
              </PublicLayout>
            }
          />
          <Route path="/request/new" element={<CustomerOnboardingPage />} />
          <Route
            path="/team-builder"
            element={
              <PublicLayout>
                <TeamBuilderPage />
              </PublicLayout>
            }
          />
          <Route
            path="/providers/:id"
            element={
              <PublicLayout>
                <ProviderProfilePage />
              </PublicLayout>
            }
          />

          <Route
            path="/login"
            element={
              <PublicLayout>
                <LoginPage />
              </PublicLayout>
            }
          />
          <Route
            path="/register"
            element={
              <PublicLayout>
                <RegisterPage />
              </PublicLayout>
            }
          />
          <Route
            path="/auth/callback"
            element={
              <PublicLayout>
                <AuthCallbackPage />
              </PublicLayout>
            }
          />
          <Route
            path="/forgot-password"
            element={
              <PublicLayout>
                <ForgotPasswordPage />
              </PublicLayout>
            }
          />
          <Route
            path="/reset-password"
            element={
              <PublicLayout>
                <ResetPasswordPage />
              </PublicLayout>
            }
          />
          <Route
            path="/verify-email"
            element={
              <PublicLayout>
                <VerifyEmailPage />
              </PublicLayout>
            }
          />

          <Route
            path="/provider/onboarding"
            element={
              <RequireNonAdmin allowAnonymous>
                <ProviderOnboardingPage />
              </RequireNonAdmin>
            }
          />

          <Route
            path="/customer/dashboard"
            element={
              <RequireNonAdmin>
                <DashboardLayout mode="customer">
                  <CustomerDashboardPage initialTab="overview" />
                </DashboardLayout>
              </RequireNonAdmin>
            }
          />
          <Route
            path="/customer/requests"
            element={
              <RequireNonAdmin>
                <DashboardLayout mode="customer">
                  <CustomerDashboardPage initialTab="requests" />
                </DashboardLayout>
              </RequireNonAdmin>
            }
          />
          <Route
            path="/customer/jobs"
            element={
              <RequireNonAdmin>
                <DashboardLayout mode="customer">
                  <CustomerDashboardPage initialTab="jobs" />
                </DashboardLayout>
              </RequireNonAdmin>
            }
          />
          <Route
            path="/customer/messages"
            element={
              <RequireNonAdmin>
                <DashboardLayout mode="customer">
                  <MessagesPage workspaceMode="customer" />
                </DashboardLayout>
              </RequireNonAdmin>
            }
          />
          <Route
            path="/customer/messages/:conversationId"
            element={
              <RequireNonAdmin>
                <DashboardLayout mode="customer">
                  <MessagesPage workspaceMode="customer" />
                </DashboardLayout>
              </RequireNonAdmin>
            }
          />
          <Route
            path="/customer/notifications"
            element={
              <RequireNonAdmin>
                <DashboardLayout mode="customer">
                  <NotificationsPage workspaceMode="customer" />
                </DashboardLayout>
              </RequireNonAdmin>
            }
          />

          <Route
            path="/provider/dashboard"
            element={
              <RequireProvider>
                <DashboardLayout mode="provider">
                  <ProviderDashboardPage initialTab="overview" />
                </DashboardLayout>
              </RequireProvider>
            }
          />
          <Route
            path="/provider/requests"
            element={
              <RequireProvider>
                <DashboardLayout mode="provider">
                  <ProviderDashboardPage initialTab="requests" />
                </DashboardLayout>
              </RequireProvider>
            }
          />
          <Route
            path="/provider/jobs"
            element={
              <RequireProvider>
                <DashboardLayout mode="provider">
                  <ProviderDashboardPage initialTab="jobs" />
                </DashboardLayout>
              </RequireProvider>
            }
          />
          <Route
            path="/provider/availability"
            element={
              <RequireProvider>
                <DashboardLayout mode="provider">
                  <ProviderAvailabilityPage />
                </DashboardLayout>
              </RequireProvider>
            }
          />
          <Route
            path="/provider/listings"
            element={
              <RequireProvider>
                <DashboardLayout mode="provider">
                  <ProviderListingsPage />
                </DashboardLayout>
              </RequireProvider>
            }
          />
          <Route
            path="/provider/portfolio"
            element={
              <RequireProvider>
                <DashboardLayout mode="provider">
                  <ProviderPortfolioPage />
                </DashboardLayout>
              </RequireProvider>
            }
          />
          <Route
            path="/provider/messages"
            element={
              <RequireProvider>
                <DashboardLayout mode="provider">
                  <MessagesPage workspaceMode="provider" />
                </DashboardLayout>
              </RequireProvider>
            }
          />
          <Route
            path="/provider/messages/:conversationId"
            element={
              <RequireProvider>
                <DashboardLayout mode="provider">
                  <MessagesPage workspaceMode="provider" />
                </DashboardLayout>
              </RequireProvider>
            }
          />
          <Route
            path="/provider/notifications"
            element={
              <RequireProvider>
                <DashboardLayout mode="provider">
                  <NotificationsPage workspaceMode="provider" />
                </DashboardLayout>
              </RequireProvider>
            }
          />

          <Route
            path="/admin/login"
            element={
              <PublicLayout>
                <AdminLoginPage />
              </PublicLayout>
            }
          />
          <Route
            path="/admin"
            element={
              <RequireAdmin>
                <DashboardLayout mode="admin">
                  <AdminDashboardPage initialTab="overview" />
                </DashboardLayout>
              </RequireAdmin>
            }
          />
          <Route
            path="/admin/users"
            element={
              <RequireAdmin>
                <DashboardLayout mode="admin">
                  <AdminUsersPage />
                </DashboardLayout>
              </RequireAdmin>
            }
          />
          <Route
            path="/admin/reviews"
            element={
              <RequireAdmin>
                <DashboardLayout mode="admin">
                  <AdminDashboardPage initialTab="reviews" />
                </DashboardLayout>
              </RequireAdmin>
            }
          />

          <Route
            path="/notifications"
            element={
              <RequireAuth>
                <ActiveDashboardShell>
                  <NotificationsPage />
                </ActiveDashboardShell>
              </RequireAuth>
            }
          />
          <Route
            path="/account/security"
            element={
              <RequireAuth>
                <ActiveDashboardShell>
                  <AccountSecurityPage />
                </ActiveDashboardShell>
              </RequireAuth>
            }
          />
          <Route
            path="/messages"
            element={
              <RequireAuth>
                <ActiveDashboardShell>
                  <MessagesPage />
                </ActiveDashboardShell>
              </RequireAuth>
            }
          />
          <Route
            path="/messages/:conversationId"
            element={
              <RequireAuth>
                <ActiveDashboardShell>
                  <MessagesPage />
                </ActiveDashboardShell>
              </RequireAuth>
            }
          />

          <Route
            path="/admin/announcements"
            element={
              <RequireAdmin>
                <DashboardLayout mode="admin">
                  <AdminAnnouncementsPage />
                </DashboardLayout>
              </RequireAdmin>
            }
          />
          <Route
            path="/admin/ai"
            element={
              <RequireAdmin>
                <DashboardLayout mode="admin">
                  <AdminAiPage />
                </DashboardLayout>
              </RequireAdmin>
            }
          />

          <Route
            path="/legal"
            element={
              <PublicLayout>
                <LegalPages />
              </PublicLayout>
            }
          />
          <Route
            path="/legal/:slug"
            element={
              <PublicLayout>
                <LegalPages />
              </PublicLayout>
            }
          />

          <Route path="/403" element={<PublicLayout><ForbiddenPage /></PublicLayout>} />
          <Route path="/500" element={<PublicLayout><ServerErrorPage /></PublicLayout>} />
          <Route path="/503" element={<PublicLayout><ServiceUnavailablePage /></PublicLayout>} />
          <Route path="/offline" element={<PublicLayout><OfflinePage /></PublicLayout>} />

          <Route path="*" element={<PublicLayout><NotFoundPage /></PublicLayout>} />
        </Routes>
            </Suspense>
      </BrowserRouter>
      </RealtimeProvider>
    </AuthProvider>
    </CookieConsentProvider>
  );
}

// Configures lazy-loaded application routes, role-based guards, layouts, and global UI providers.
