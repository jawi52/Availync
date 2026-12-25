import { findAreaCoordinates } from '../data/pakistanLocations.js';
import { usePakistanLocations } from '../utils/usePakistanLocations.js';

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
  const { cities, areas, loadingCities, loadingAreas } = usePakistanLocations(city, area);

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
    const matched = areas.find((a) => a.name === nextArea);
    const coords =
      matched && matched.latitude != null && matched.longitude != null
        ? { latitude: matched.latitude, longitude: matched.longitude, label: `${nextArea}, ${city}` }
        : findAreaCoordinates(city, nextArea);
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
          className="form-select av-select av-select-pill"
          value={city}
          onChange={handleCityChange}
          disabled={disabled}
        >
          <option value="">{loadingCities && cities.length === 0 ? 'Loading cities...' : 'Select city'}</option>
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
          className="form-select av-select av-select-pill"
          value={area}
          onChange={handleAreaChange}
          disabled={disabled || !city}
        >
          <option value="">
            {!city
              ? 'Select a city first'
              : loadingAreas && areas.length === 0
                ? 'Loading areas...'
                : `Select area in ${city}`}
          </option>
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
