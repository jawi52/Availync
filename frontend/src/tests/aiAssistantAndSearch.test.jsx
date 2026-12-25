import { render, screen, fireEvent, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import AvailyncAssistantWidget from '../components/AvailyncAssistantWidget.jsx';

vi.mock('../context/AuthContext.jsx', () => ({
  useAuth: () => ({ user: { id: 1, displayName: 'Ahmad Customer' } }),
}));

const sendMock = vi.fn();
const clearMock = vi.fn();

vi.mock('../services/aiApi.js', () => ({
  aiApi: {
    sendAssistantMessage: (...args) => sendMock(...args),
    clearAssistantConversation: (...args) => clearMock(...args),
  },
}));

describe('AvailyncAssistantWidget', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    sessionStorage.clear();
    Element.prototype.scrollIntoView = vi.fn();
  });

  it('opens and closes chatbot panel, sends message, displays fallback badge, and clears history', async () => {
    sendMock.mockResolvedValueOnce({
      conversationId: 'conv_123',
      reply: 'You can compare offers under My Requests.',
      providerUsed: 'Groq',
      modelUsed: 'openai/gpt-oss-120b',
      fallbackUsed: true,
      suggestedActions: [{ label: 'My Requests', route: '/customer/requests', kind: 'navigate' }],
      attachedSearchResults: null,
      timestampUtc: '2026-12-08T12:00:00Z',
    });
    clearMock.mockResolvedValueOnce({ conversationId: 'conv_123', cleared: true });

    render(
      <MemoryRouter>
        <AvailyncAssistantWidget />
      </MemoryRouter>
    );

    const fab = screen.getByRole('button', { name: /open availync ai assistant/i });
    expect(fab).toBeInTheDocument();

    fireEvent.click(fab);
    expect(screen.getByRole('dialog', { name: /availync ai assistant/i })).toBeInTheDocument();

    const input = screen.getByLabelText(/ask availync ai assistant/i);
    fireEvent.change(input, { target: { value: 'How do offers work?' } });
    fireEvent.click(screen.getByRole('button', { name: /send message/i }));

    await waitFor(() => {
      expect(screen.getByText(/you can compare offers under my requests/i)).toBeInTheDocument();
    });
    expect(screen.getByText(/fallback \(groq\)/i)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /my requests/i })).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /clear conversation/i }));
    await waitFor(() => {
      expect(clearMock).toHaveBeenCalledWith('conv_123', expect.any(String));
    });
    expect(screen.queryByText(/you can compare offers under my requests/i)).not.toBeInTheDocument();
  });

  it('shows error and retry button when assistant request fails', async () => {
    sendMock.mockRejectedValueOnce(new Error('Network error'));

    render(
      <MemoryRouter>
        <AvailyncAssistantWidget />
      </MemoryRouter>
    );

    fireEvent.click(screen.getByRole('button', { name: /open availync ai assistant/i }));
    fireEvent.change(screen.getByLabelText(/ask availync ai assistant/i), {
      target: { value: 'Help me' },
    });
    fireEvent.click(screen.getByRole('button', { name: /send message/i }));

    await waitFor(() => {
      expect(screen.getByText(/network error/i)).toBeInTheDocument();
    });
    expect(screen.getByRole('button', { name: /retry/i })).toBeInTheDocument();
  });

  it('supports pointer dragging, persists position across remounts, clamps to viewport, and resets', async () => {
    localStorage.clear();
    Object.defineProperty(window, 'innerWidth', { writable: true, configurable: true, value: 1280 });
    Object.defineProperty(window, 'innerHeight', { writable: true, configurable: true, value: 800 });

    const { unmount } = render(
      <MemoryRouter>
        <AvailyncAssistantWidget />
      </MemoryRouter>
    );

    const fab = screen.getByRole('button', { name: /open availync ai assistant/i });
    fab.getBoundingClientRect = () => ({ left: 1200, top: 660, right: 1254, bottom: 714, width: 54, height: 54 });

    // Drag up-left by (-900, -400) -> clamped inside viewport (300, 260)
    fireEvent.pointerDown(fab, { pointerId: 1, pointerType: 'mouse', button: 0, clientX: 1227, clientY: 687 });
    fireEvent.pointerMove(window, { pointerId: 1, clientX: 327, clientY: 287 });
    fireEvent.pointerUp(window, { pointerId: 1, clientX: 327, clientY: 287 });
    fireEvent.click(fab);

    // Dragging must NOT open the dialog
    expect(screen.queryByRole('dialog', { name: /availync ai assistant/i })).not.toBeInTheDocument();

    const saved = JSON.parse(localStorage.getItem('availync_ai_fab_pos_v1'));
    expect(saved).toEqual({ x: 300, y: 260 });
    expect(fab.style.left).toBe('300px');
    expect(fab.style.top).toBe('260px');

    // Remount simulates page refresh / navigation
    unmount();
    render(
      <MemoryRouter>
        <AvailyncAssistantWidget />
      </MemoryRouter>
    );
    const fab2 = screen.getByRole('button', { name: /open availync ai assistant/i });
    expect(fab2.style.left).toBe('300px');
    expect(fab2.style.top).toBe('260px');

    // Clicking normally opens dialog and shows Reset assistant position button
    fireEvent.click(fab2);
    expect(screen.getByRole('dialog', { name: /availync ai assistant/i })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /reset assistant position/i }));
    expect(localStorage.getItem('availync_ai_fab_pos_v1')).toBeNull();
    expect(fab2.style.left).toBe('');
  });
});
