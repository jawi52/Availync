import { useEffect, useLayoutEffect } from 'react';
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
import AdminAiPage from './pages/AdminAiPage.jsx';
import AdminAnnouncementsPage from './pages/AdminAnnouncementsPage.jsx';
import AdminDashboardPage from './pages/AdminDashboardPage.jsx';
import AdminLoginPage from './pages/AdminLoginPage.jsx';
import AdminUsersPage from './pages/AdminUsersPage.jsx';
import AccountSecurityPage from './pages/AccountSecurityPage.jsx';
import { ForgotPasswordPage, ResetPasswordPage, VerifyEmailPage } from './pages/AuthActionsPage.jsx';
import CustomerDashboardPage from './pages/CustomerDashboardPage.jsx';
import CustomerOnboardingPage from './pages/CustomerOnboardingPage.jsx';
import {
  ForbiddenPage,
  NotFoundPage,
  OfflinePage,
  ServerErrorPage,
  ServiceUnavailablePage,
} from './pages/ErrorPages.jsx';
import ExplorePage from './pages/ExplorePage.jsx';
import LandingPage from './pages/LandingPage.jsx';
import LegalPages from './pages/LegalPages.jsx';
import LoginPage from './pages/LoginPage.jsx';
import MessagesPage from './pages/MessagesPage.jsx';
import NotificationsPage from './pages/NotificationsPage.jsx';
import ProviderAvailabilityPage from './pages/ProviderAvailabilityPage.jsx';
import ProviderDashboardPage from './pages/ProviderDashboardPage.jsx';
import { ProviderListingsPage, ProviderPortfolioPage } from './pages/ProviderManagePages.jsx';
import ProviderOnboardingPage from './pages/ProviderOnboardingPage.jsx';
import ProviderProfilePage from './pages/ProviderProfilePage.jsx';
import RegisterPage from './pages/RegisterPage.jsx';
import SearchResultsPage from './pages/SearchResultsPage.jsx';
import TeamBuilderPage from './pages/TeamBuilderPage.jsx';
import { LoadingState } from './components/StateBanner.jsx';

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

          <Route path="/provider/onboarding" element={<ProviderOnboardingPage />} />

          <Route
            path="/customer/dashboard"
            element={
              <RequireAuth>
                <DashboardLayout mode="customer">
                  <CustomerDashboardPage initialTab="overview" />
                </DashboardLayout>
              </RequireAuth>
            }
          />
          <Route
            path="/customer/requests"
            element={
              <RequireAuth>
                <DashboardLayout mode="customer">
                  <CustomerDashboardPage initialTab="requests" />
                </DashboardLayout>
              </RequireAuth>
            }
          />
          <Route
            path="/customer/jobs"
            element={
              <RequireAuth>
                <DashboardLayout mode="customer">
                  <CustomerDashboardPage initialTab="jobs" />
                </DashboardLayout>
              </RequireAuth>
            }
          />
          <Route
            path="/customer/messages"
            element={
              <RequireAuth>
                <DashboardLayout mode="customer">
                  <MessagesPage workspaceMode="customer" />
                </DashboardLayout>
              </RequireAuth>
            }
          />
          <Route
            path="/customer/messages/:conversationId"
            element={
              <RequireAuth>
                <DashboardLayout mode="customer">
                  <MessagesPage workspaceMode="customer" />
                </DashboardLayout>
              </RequireAuth>
            }
          />
          <Route
            path="/customer/notifications"
            element={
              <RequireAuth>
                <DashboardLayout mode="customer">
                  <NotificationsPage workspaceMode="customer" />
                </DashboardLayout>
              </RequireAuth>
            }
          />

          <Route
            path="/provider/dashboard"
            element={
              <RequireAuth>
                <DashboardLayout mode="provider">
                  <ProviderDashboardPage initialTab="overview" />
                </DashboardLayout>
              </RequireAuth>
            }
          />
          <Route
            path="/provider/requests"
            element={
              <RequireAuth>
                <DashboardLayout mode="provider">
                  <ProviderDashboardPage initialTab="requests" />
                </DashboardLayout>
              </RequireAuth>
            }
          />
          <Route
            path="/provider/jobs"
            element={
              <RequireAuth>
                <DashboardLayout mode="provider">
                  <ProviderDashboardPage initialTab="jobs" />
                </DashboardLayout>
              </RequireAuth>
            }
          />
          <Route
            path="/provider/availability"
            element={
              <RequireAuth>
                <DashboardLayout mode="provider">
                  <ProviderAvailabilityPage />
                </DashboardLayout>
              </RequireAuth>
            }
          />
          <Route
            path="/provider/listings"
            element={
              <RequireAuth>
                <DashboardLayout mode="provider">
                  <ProviderListingsPage />
                </DashboardLayout>
              </RequireAuth>
            }
          />
          <Route
            path="/provider/portfolio"
            element={
              <RequireAuth>
                <DashboardLayout mode="provider">
                  <ProviderPortfolioPage />
                </DashboardLayout>
              </RequireAuth>
            }
          />
          <Route
            path="/provider/messages"
            element={
              <RequireAuth>
                <DashboardLayout mode="provider">
                  <MessagesPage workspaceMode="provider" />
                </DashboardLayout>
              </RequireAuth>
            }
          />
          <Route
            path="/provider/messages/:conversationId"
            element={
              <RequireAuth>
                <DashboardLayout mode="provider">
                  <MessagesPage workspaceMode="provider" />
                </DashboardLayout>
              </RequireAuth>
            }
          />
          <Route
            path="/provider/notifications"
            element={
              <RequireAuth>
                <DashboardLayout mode="provider">
                  <NotificationsPage workspaceMode="provider" />
                </DashboardLayout>
              </RequireAuth>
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
      </BrowserRouter>
      </RealtimeProvider>
    </AuthProvider>
    </CookieConsentProvider>
  );
}
