import { useMemo } from 'react';
import { findAreaCoordinates, getAreasForCity, getCities } from '../data/pakistanLocations.js';

/**
 * Two-stage Pakistan-wide hierarchical location selector (City -> Area).
 * Changing the city clears the previously selected area.
 */
export default function LocationSelector({
  city = '',
  area = '',
  onChange,
  cityLabel = 'City',
  areaLabel = 'Area',
  required = false,
  disabled = false,
  compact = false,
}) {
  const cities = useMemo(() => getCities(), []);
  const areas = useMemo(() => getAreasForCity(city), [city]);

  const handleCityChange = (e) => {
    const nextCity = e.target.value;
    onChange({
      city: nextCity,
      area: '',
      latitude: null,
      longitude: null,
      label: '',
    });
  };

  const handleAreaChange = (e) => {
    const nextArea = e.target.value;
    const coords = findAreaCoordinates(city, nextArea);
    onChange({
      city,
      area: nextArea,
      latitude: coords ? coords.latitude : null,
      longitude: coords ? coords.longitude : null,
      label: coords ? coords.label : '',
    });
  };

  const colClass = compact ? 'col-12 col-sm-6' : 'col-md-6';

  return (
    <div className="row g-3">
      <div className={colClass}>
        <label className="form-label small fw-semibold">
          {cityLabel}
          {required ? ' *' : ''}
        </label>
        <select
          aria-label={cityLabel}
          className="av-input av-input-pill form-select"
          value={city}
          onChange={handleCityChange}
          disabled={disabled}
        >
          <option value="">Select city</option>
          {cities.map((c) => (
            <option key={c} value={c}>
              {c}
            </option>
          ))}
        </select>
      </div>

      <div className={colClass}>
        <label className="form-label small fw-semibold">
          {areaLabel}
          {required ? ' *' : ''}
        </label>
        <select
          aria-label={areaLabel}
          className="av-input av-input-pill form-select"
          value={area}
          onChange={handleAreaChange}
          disabled={disabled || !city}
        >
          <option value="">{city ? `Select area in ${city}` : 'Select a city first'}</option>
          {areas.map((a) => (
            <option key={`${city}-${a.name}`} value={a.name}>
              {a.name}
            </option>
          ))}
        </select>
      </div>
    </div>
  );
}
