import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, fireEvent, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import SearchResultsPage from '../pages/SearchResultsPage.jsx';

vi.mock('../services/catalogueApi.js', () => ({
  catalogueApi: {
    getCategories: vi.fn(),
    getCategorySkills: vi.fn(),
  },
}));

vi.mock('../services/searchApi.js', () => ({
  searchApi: {
    search: vi.fn(),
    searchRelaxed: vi.fn(),
  },
}));

import { catalogueApi } from '../services/catalogueApi.js';
import { searchApi } from '../services/searchApi.js';

describe('SearchResultsPage zero-result diagnosis and relaxation apply', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    catalogueApi.getCategories.mockResolvedValue([{ id: 1, name: 'Electrician' }]);
    catalogueApi.getCategorySkills.mockResolvedValue([{ id: 10, name: 'UPS Repair' }]);
  });

  it('shows only the reason when 0 providers match and applies overrides on click', async () => {
    searchApi.search.mockResolvedValue({
      results: [],
      stageFunnel: [
        { stage: 'Category', candidatesPassed: 5 },
        { stage: 'Budget', candidatesPassed: 0 },
      ],
      diagnosis: {
        limitingConstraints: [6],
        explanation: '5 providers offer this category, but none fits your budget of PKR 500.',
      },
      relaxationSuggestions: [
        {
          kind: 2,
          description: 'Increase your budget from PKR 500 to PKR 1,500: 2 providers match.',
          providerCount: 2,
          overrides: { searchRadiusKm: null, minRating: null, budget: 1500 },
        },
      ],
    });

    searchApi.searchRelaxed.mockResolvedValue({
      results: [
        {
          provider: {
            id: 42,
            name: 'Ali Electrician',
            rating: 4.8,
            reviewCount: 4,
            completedJobs: 3,
            claimedExperienceYears: 5,
          },
          budgetStatus: 'WithinBudget',
          quotedPrice: 1400,
          distanceKm: 2.1,
          reasons: ['Fits updated budget'],
        },
      ],
      stageFunnel: [],
    });

    render(
      <MemoryRouter initialEntries={['/search?categoryId=1&city=Lahore&area=Anarkali&budget=500']}>
        <SearchResultsPage />
      </MemoryRouter>
    );

    expect(
      await screen.findByText('5 providers offer this category, but none fits your budget of PKR 500.')
    ).toBeInTheDocument();
    expect(screen.queryByText('Search funnel breakdown')).toBeNull();

    const applyBtn = screen.getByRole('button', {
      name: /Apply: Increase your budget from PKR 500 to PKR 1,500/i,
    });
    fireEvent.click(applyBtn);

    await waitFor(() =>
      expect(searchApi.searchRelaxed).toHaveBeenCalledWith(
        expect.objectContaining({ categoryId: 1, budget: 500 }),
        { searchRadiusKm: null, budget: 1500, minRating: null }
      )
    );

    expect(await screen.findByText('Ali Electrician')).toBeInTheDocument();
  });

  it('offers one-click skill removal when skills block all matches', async () => {
    searchApi.search
      .mockResolvedValueOnce({
        results: [],
        stageFunnel: [],
        diagnosis: {
          limitingConstraints: ['Skills'],
          explanation: '5 providers offer this category, but none offers all 1 skill(s) you asked for.',
        },
        relaxationSuggestions: [],
      })
      .mockResolvedValueOnce({
        results: [
          {
            provider: {
              id: 43,
              name: 'Bilal Electric',
              rating: 4.5,
              reviewCount: 2,
              completedJobs: 1,
              claimedExperienceYears: 4,
            },
            distanceKm: 3.0,
          },
        ],
        stageFunnel: [],
      });

    render(
      <MemoryRouter initialEntries={['/search?categoryId=1&city=Lahore&area=Anarkali&skills=10']}>
        <SearchResultsPage />
      </MemoryRouter>
    );

    const fixBtn = await screen.findByRole('button', { name: 'Apply: Remove skill filters' });
    fireEvent.click(fixBtn);

    await waitFor(() =>
      expect(searchApi.search).toHaveBeenLastCalledWith(
        expect.objectContaining({ categoryId: 1, requiredSkillIds: [] })
      )
    );
    expect(await screen.findByText('Bilal Electric')).toBeInTheDocument();
  });

  it('renders search radius select with full options and roomy non-clipping responsive column classes', async () => {
    const { container } = render(
      <MemoryRouter initialEntries={['/search']}>
        <SearchResultsPage />
      </MemoryRouter>
    );

    const radiusSelect = await screen.findByLabelText(/search radius/i);
    expect(radiusSelect).toHaveClass('av-select-compact');
    expect(radiusSelect.parentElement.className).toContain('col-12');
    expect(radiusSelect.parentElement.className).toContain('col-sm-6');
    expect(radiusSelect.parentElement.className).not.toContain('col-4');
    expect(radiusSelect.parentElement.className).not.toContain('col-sm-2');

    const values = Array.from(container.querySelectorAll('#filter-radius option')).map((o) => o.value);
    expect(values).toEqual(['5', '10', '20', '50']);
  });

  it('renders near-miss availability badge alongside exact match', async () => {
    searchApi.search.mockResolvedValue({
      results: [
        {
          provider: {
            id: 1,
            name: 'Exact Match Pro',
            rating: 4.5,
            reviewCount: 10,
            completedJobs: 12,
            claimedExperienceYears: 5,
          },
          distanceKm: 1.2,
          budgetStatus: 'WithinBudget',
          quotedPrice: 1200,
          reasons: ['1.2 km away'],
          isNearMissAvailability: false,
        },
        {
          provider: {
            id: 2,
            name: 'Nearby Slot Pro',
            rating: 4.9,
            reviewCount: 25,
            completedJobs: 30,
            claimedExperienceYears: 8,
          },
          distanceKm: 1.5,
          budgetStatus: 'WithinBudget',
          quotedPrice: 1500,
          reasons: ['Available 30 min after requested time', '1.5 km away'],
          isNearMissAvailability: true,
          availabilityOffsetMinutes: 30,
          availabilityNote: 'Available 30 min after requested time',
        },
      ],
      stageFunnel: [],
    });

    render(
      <MemoryRouter initialEntries={['/search?categoryId=1&city=Lahore&area=Anarkali']}>
        <SearchResultsPage />
      </MemoryRouter>
    );

    expect(await screen.findByText('Exact Match Pro')).toBeInTheDocument();
    expect(await screen.findByText('Nearby Slot Pro')).toBeInTheDocument();
    expect(screen.getAllByText('Available 30 min after requested time').length).toBeGreaterThanOrEqual(1);
    expect(screen.getByText('Best match')).toBeInTheDocument();
  });

  it('renders responsive wrapping empty state with long explanation and no relaxation suggestions', async () => {
    searchApi.search.mockResolvedValue({
      results: [],
      stageFunnel: [],
      diagnosis: {
        limitingConstraints: ['Category'],
        explanation:
          'No_unbroken_long_token_provider_service_matched_your_specialized_natural_language_request_in_this_area.',
      },
      relaxationSuggestions: [],
    });

    render(
      <MemoryRouter initialEntries={['/search?categoryId=1&city=Lahore&area=Anarkali']}>
        <SearchResultsPage />
      </MemoryRouter>
    );

    const emptyCard = await screen.findByTestId('search-empty-state');
    expect(emptyCard.className).toContain('overflow-hidden');
    const resetBtn = emptyCard.querySelector('button');
    expect(resetBtn).not.toBeNull();
    expect(resetBtn).toHaveClass('av-btn-wrap');
  });

  it('renders inline service area map by default and supports show/hide toggle', async () => {
    render(
      <MemoryRouter initialEntries={['/search']}>
        <SearchResultsPage />
      </MemoryRouter>
    );

    const mapCard = await screen.findByTestId('search-results-map');
    expect(mapCard).toBeInTheDocument();
    const toggleBtn = screen.getByRole('button', { name: /hide map/i });
    fireEvent.click(toggleBtn);
    expect(screen.getByRole('button', { name: /show map/i })).toBeInTheDocument();
  });
});
