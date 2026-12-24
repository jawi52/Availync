import { useEffect, useMemo, useState } from 'react';
import { findAreaCoordinates, getAreasForCity, getCities } from '../data/pakistanLocations.js';
import { locationsApi } from '../services/locationsApi.js';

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
  const staticCities = useMemo(() => getCities(), []);
  const staticAreas = useMemo(() => getAreasForCity(city), [city]);

  const [apiCities, setApiCities] = useState(null);
  const [apiAreasState, setApiAreasState] = useState({ city: '', items: null });
  const [loadingCities, setLoadingCities] = useState(true);

  useEffect(() => {
    let active = true;
    locationsApi
      .getCities()
      .then((rows) => {
        if (!active) return;
        const names = Array.isArray(rows)
          ? rows
              .map((r) => (typeof r === 'string' ? r : r?.name))
              .filter(Boolean)
          : [];
        setApiCities(names.length > 0 ? Array.from(new Set(names)).sort() : null);
      })
      .catch(() => {
        if (active) setApiCities(null);
      })
      .finally(() => {
        if (active) setLoadingCities(false);
      });
    return () => {
      active = false;
    };
  }, []);

  useEffect(() => {
    if (!city) {
      return undefined;
    }

    let active = true;
    locationsApi
      .getAreas(city)
      .then((rows) => {
        if (!active) return;
        const mapped = Array.isArray(rows)
          ? rows
              .filter((r) => r?.name && r.latitude != null && r.longitude != null)
              .map((r) => ({
                name: r.name,
                latitude: Number(r.latitude),
                longitude: Number(r.longitude),
              }))
          : [];
        setApiAreasState({ city, items: mapped.length > 0 ? mapped : null });
      })
      .catch(() => {
        if (active) setApiAreasState({ city, items: null });
      });

    return () => {
      active = false;
    };
  }, [city]);

  const apiAreas = apiAreasState.city === city ? apiAreasState.items : null;
  const loadingAreas = Boolean(city) && apiAreasState.city !== city;

  const cities = useMemo(() => {
    const base = apiCities && apiCities.length > 0 ? apiCities : staticCities;
    if (city && !base.includes(city)) {
      return [city, ...base];
    }
    return base;
  }, [apiCities, staticCities, city]);

  const areas = useMemo(() => {
    const base = apiAreas && apiAreas.length > 0 ? apiAreas : staticAreas;
    if (area && !base.some((a) => a.name === area)) {
      return [{ name: area, latitude: null, longitude: null }, ...base];
    }
    return base;
  }, [apiAreas, staticAreas, area]);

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
