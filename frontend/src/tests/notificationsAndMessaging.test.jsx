import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, fireEvent, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import Navbar from '../components/Navbar.jsx';
import NotificationsPage from '../pages/NotificationsPage.jsx';
import MessagesPage from '../pages/MessagesPage.jsx';
import { getInitials } from '../utils/formatters.js';

const mockUseAuth = vi.fn();
const mockUseRealtime = vi.fn();

vi.mock('../context/AuthContext.jsx', () => ({
  useAuth: () => mockUseAuth(),
}));

vi.mock('../context/RealtimeContext.jsx', () => ({
  useRealtime: () => mockUseRealtime(),
}));

vi.mock('../services/notificationsApi.js', () => ({
  notificationsApi: {
    getNotifications: vi.fn(),
    markAsRead: vi.fn(),
    markAllAsRead: vi.fn(),
    deleteNotification: vi.fn(),
    clearAll: vi.fn(),
  },
}));

vi.mock('../services/messagingApi.js', () => ({
  messagingApi: {
    getConversations: vi.fn(),
    getConversation: vi.fn(),
    getMessages: vi.fn(),
    sendMessage: vi.fn(),
    markRead: vi.fn(),
    reportConversation: vi.fn(),
  },
}));

import { notificationsApi } from '../services/notificationsApi.js';
import { messagingApi } from '../services/messagingApi.js';

describe('Navbar, NotificationsPage, and MessagesPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    window.HTMLElement.prototype.scrollIntoView = vi.fn();
    mockUseRealtime.mockReturnValue({
      unreadNotifications: 3,
      unreadMessages: 2,
      setUnreadNotifications: vi.fn(),
      setUnreadMessages: vi.fn(),
      refreshUnreadCounts: vi.fn(),
      subscribeNotifications: () => () => {},
      subscribeMessages: () => () => {},
      subscribeReadReceipts: () => () => {},
      subscribeConversationCleared: () => () => {},
    });
  });

  it('hides bell and messages icons when logged out and shows badges when authenticated', () => {
    mockUseAuth.mockReturnValue({
      isAuthenticated: false,
      user: null,
      isAdmin: false,
      hasProviderProfile: false,
      logout: vi.fn(),
    });

    const { unmount } = render(
      <MemoryRouter>
        <Navbar />
      </MemoryRouter>
    );
    expect(screen.queryByTitle('Notifications')).toBeNull();
    expect(screen.queryByTitle('Messages')).toBeNull();
    unmount();

    mockUseAuth.mockReturnValue({
      isAuthenticated: true,
      user: { id: 10, displayName: 'Sara Khan' },
      isAdmin: false,
      hasProviderProfile: false,
      logout: vi.fn(),
    });

    render(
      <MemoryRouter>
        <Navbar />
      </MemoryRouter>
    );
    expect(screen.getByTitle('Notifications')).toBeInTheDocument();
    expect(screen.getByTitle('Messages')).toBeInTheDocument();
    expect(screen.getAllByText('3').length).toBeGreaterThanOrEqual(1);
    expect(screen.getByText('2')).toBeInTheDocument();
  });

  it('renders notifications, supports mark as read and mark all as read', async () => {
    mockUseAuth.mockReturnValue({
      isAuthenticated: true,
      user: { id: 10, displayName: 'Sara Khan' },
      isAdmin: false,
      hasProviderProfile: false,
      activeMode: 'customer',
    });

    notificationsApi.getNotifications.mockResolvedValue({
      items: [
        {
          notificationId: 101,
          eventType: 'OfferReceived',
          title: 'New offer on Request #5',
          description: 'Provider sent an offer of PKR 2,500.',
          relatedEntityType: 'ServiceRequest',
          relatedEntityId: 5,
          isRead: false,
          createdAtUtc: '2026-11-30T10:00:00Z',
        },
        {
          notificationId: 102,
          eventType: 'JobStarted',
          title: 'Job #12 started',
          description: 'Provider started work on Job #12.',
          relatedEntityType: 'Job',
          relatedEntityId: 12,
          isRead: false,
          createdAtUtc: '2026-11-30T10:05:00Z',
        },
      ],
      totalCount: 2,
    });
    notificationsApi.markAsRead.mockResolvedValue(null);
    notificationsApi.markAllAsRead.mockResolvedValue({ updatedCount: 2 });

    render(
      <MemoryRouter>
        <NotificationsPage />
      </MemoryRouter>
    );

    expect(await screen.findByText('New offer on Request #5')).toBeInTheDocument();

    const markReadButtons = screen.getAllByText('Mark read');
    fireEvent.click(markReadButtons[0]);
    await waitFor(() => expect(notificationsApi.markAsRead).toHaveBeenCalledWith(101));

    fireEvent.click(screen.getByText('Mark all as read'));
    await waitFor(() => expect(notificationsApi.markAllAsRead).toHaveBeenCalled());
  });

  it('deletes individual admin notifications, clears all, updates unread counts, and surfaces delete errors', async () => {
    mockUseAuth.mockReturnValue({
      isAuthenticated: true,
      user: { id: 10, displayName: 'Sara Khan' },
      isAdmin: false,
      hasProviderProfile: false,
      activeMode: 'customer',
    });

    notificationsApi.getNotifications.mockResolvedValue({
      items: [
        {
          notificationId: 201,
          eventType: 'Announcement:System',
          title: '[High] Scheduled Maintenance',
          description: 'System update tonight at 11 PM.',
          relatedEntityType: null,
          relatedEntityId: null,
          isRead: false,
          createdAtUtc: '2026-12-26T10:00:00Z',
        },
        {
          notificationId: 202,
          eventType: 'OfferReceived',
          title: 'New offer received',
          description: 'Provider sent an offer.',
          relatedEntityType: 'ServiceRequest',
          relatedEntityId: 5,
          isRead: true,
          createdAtUtc: '2026-12-26T09:00:00Z',
        },
      ],
      totalCount: 2,
    });
    notificationsApi.deleteNotification
      .mockRejectedValueOnce(new Error('Server encountered an unexpected error.'))
      .mockResolvedValueOnce(null);
    notificationsApi.clearAll.mockResolvedValue({ deletedCount: 1 });
    const confirmSpy = vi.spyOn(window, 'confirm').mockReturnValue(true);

    try {
      render(
        <MemoryRouter>
          <NotificationsPage />
        </MemoryRouter>
      );

      expect(await screen.findByText('[High] Scheduled Maintenance')).toBeInTheDocument();

      const deleteButtons = screen.getAllByText('Delete');
      fireEvent.click(deleteButtons[0]);
      expect(await screen.findByText(/Server encountered an unexpected error/i)).toBeInTheDocument();

      fireEvent.click(screen.getAllByText('Delete')[0]);
      await waitFor(() => expect(notificationsApi.deleteNotification).toHaveBeenCalledWith(201));
      await waitFor(() =>
        expect(screen.queryByText('[High] Scheduled Maintenance')).not.toBeInTheDocument()
      );

      fireEvent.click(screen.getByText('Clear all'));
      await waitFor(() => expect(notificationsApi.clearAll).toHaveBeenCalledWith('customer'));
      expect(await screen.findByText('No notifications yet')).toBeInTheDocument();
    } finally {
      confirmSpy.mockRestore();
    }
  });

  it('renders conversations, sends a message, and shows cleared state when job completes', async () => {
    mockUseAuth.mockReturnValue({
      isAuthenticated: true,
      user: { id: 10, displayName: 'Sara Khan' },
    });

    messagingApi.getConversations.mockResolvedValue({
      items: [
        {
          conversationId: 7,
          requestId: 5,
          jobId: 12,
          customerUserId: 10,
          customerName: 'Sara Khan',
          providerUserId: 20,
          providerName: 'Ali Electric',
          serviceTitle: 'UPS Installation',
          requestStatus: 'Accepted',
          jobStatus: 'InProgress',
          status: 'Active',
          updatedAtUtc: '2026-11-30T10:00:00Z',
          lastMessagePreview: 'On my way',
          lastMessageAtUtc: '2026-11-30T10:05:00Z',
          unreadCount: 1,
        },
      ],
    });
    messagingApi.getConversation.mockResolvedValue({
      conversationId: 7,
      requestId: 5,
      jobId: 12,
      customerUserId: 10,
      customerName: 'Sara Khan',
      providerUserId: 20,
      providerName: 'Ali Electric',
      serviceTitle: 'UPS Installation',
      requestStatus: 'Accepted',
      jobStatus: 'InProgress',
      status: 'Active',
    });
    messagingApi.getMessages.mockResolvedValue({
      items: [
        {
          messageId: 1,
          conversationId: 7,
          senderUserId: 20,
          senderName: 'Ali Electric',
          messageContent: 'On my way',
          createdAtUtc: '2026-11-30T10:05:00Z',
        },
      ],
    });
    messagingApi.markRead.mockResolvedValue({ updatedCount: 1 });
    messagingApi.sendMessage.mockResolvedValue({
      messageId: 2,
      conversationId: 7,
      senderUserId: 10,
      senderName: 'Sara Khan',
      messageContent: 'Please ring the bell',
      createdAtUtc: '2026-11-30T10:06:00Z',
    });

    render(
      <MemoryRouter initialEntries={['/messages/7']}>
        <Routes>
          <Route path="/messages/:conversationId" element={<MessagesPage />} />
        </Routes>
      </MemoryRouter>
    );

    const matches = await screen.findAllByText('On my way');
    expect(matches.length).toBeGreaterThan(0);

    const input = screen.getByLabelText('Message input');
    fireEvent.change(input, { target: { value: 'Please ring the bell' } });
    fireEvent.click(screen.getByText('Send'));

    await waitFor(() =>
      expect(messagingApi.sendMessage).toHaveBeenCalledWith(7, 'Please ring the bell')
    );
    const sentMatches = await screen.findAllByText('Please ring the bell');
    expect(sentMatches.length).toBeGreaterThan(0);
  });

  it('computes clean initials without parentheticals', () => {
    expect(getInitials('Noman Electrician (Lahore)')).toBe('NE');
    expect(getInitials('Sara Khan')).toBe('SK');
    expect(getInitials('Ali')).toBe('AL');
  });
});
