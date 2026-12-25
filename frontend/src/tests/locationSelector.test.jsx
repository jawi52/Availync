import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import LocationSelector from '../components/LocationSelector.jsx';
import { locationsApi } from '../services/locationsApi.js';
import { resetLocationCacheForTests } from '../utils/usePakistanLocations.js';

vi.mock('../services/locationsApi.js', () => ({
  locationsApi: {
    getCities: vi.fn(),
    getAreas: vi.fn(),
  },
}));

describe('LocationSelector', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    resetLocationCacheForTests();
  });

  it('loads cities and areas from locationsApi and emits coordinates on selection', async () => {
    locationsApi.getCities.mockResolvedValue([
      { locationId: 10, name: 'Multan', latitude: 30.1575, longitude: 71.5249 },
      { locationId: 11, name: 'Lahore', latitude: 31.5204, longitude: 74.3587 },
    ]);
    locationsApi.getAreas.mockResolvedValue([
      { locationId: 101, name: 'Cantt', latitude: 30.198, longitude: 71.4687 },
    ]);

    const onChange = vi.fn();
    const { rerender } = render(<LocationSelector city="" area="" onChange={onChange} />);

    await waitFor(() => {
      expect(screen.getByRole('option', { name: 'Multan' })).toBeInTheDocument();
    });

    fireEvent.change(screen.getByLabelText('City'), { target: { value: 'Multan' } });
    expect(onChange).toHaveBeenCalledWith({
      city: 'Multan',
      area: '',
      latitude: null,
      longitude: null,
      label: '',
    });

    rerender(<LocationSelector city="Multan" area="" onChange={onChange} />);
    await waitFor(() => {
      expect(screen.getByRole('option', { name: 'Cantt' })).toBeInTheDocument();
    });

    fireEvent.change(screen.getByLabelText('Area'), { target: { value: 'Cantt' } });
    expect(onChange).toHaveBeenLastCalledWith({
      city: 'Multan',
      area: 'Cantt',
      latitude: 30.198,
      longitude: 71.4687,
      label: 'Cantt, Multan',
    });
  });

  it('falls back to static pakistanLocations when locationsApi returns empty', async () => {
    locationsApi.getCities.mockResolvedValue([]);
    locationsApi.getAreas.mockResolvedValue([]);

    const onChange = vi.fn();
    render(<LocationSelector city="Lahore" area="" onChange={onChange} />);

    await waitFor(() => {
      expect(screen.getByRole('option', { name: 'Gulberg' })).toBeInTheDocument();
    });

    fireEvent.change(screen.getByLabelText('Area'), { target: { value: 'Gulberg' } });
    expect(onChange).toHaveBeenLastCalledWith({
      city: 'Lahore',
      area: 'Gulberg',
      latitude: 31.518,
      longitude: 74.351,
      label: 'Gulberg, Lahore',
    });
  });
});
