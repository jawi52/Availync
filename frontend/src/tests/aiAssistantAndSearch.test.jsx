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
      providerUsed: 'Ollama',
      modelUsed: 'qwen2.5:1.5b',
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
    expect(screen.getByText(/local fallback \(ollama\)/i)).toBeInTheDocument();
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
});
