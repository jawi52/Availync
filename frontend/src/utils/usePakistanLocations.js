import { useEffect, useMemo, useState } from 'react';
import { getAreasForCity, getCities } from '../data/pakistanLocations.js';
import { locationsApi } from '../services/locationsApi.js';

let cachedApiCities = null;
let citiesPromise = null;
const cachedApiAreasByCity = new Map();
const areaPromisesByCity = new Map();

function fetchApiCities() {
  if (cachedApiCities) return Promise.resolve(cachedApiCities);
  if (!citiesPromise) {
    citiesPromise = locationsApi
      .getCities()
      .then((rows) => {
        const names = Array.isArray(rows)
          ? rows
              .map((r) => (typeof r === 'string' ? r : r?.name))
              .filter(Boolean)
          : [];
        cachedApiCities = names;
        return names;
      })
      .catch(() => {
        cachedApiCities = [];
        return [];
      })
      .finally(() => {
        citiesPromise = null;
      });
  }
  return citiesPromise;
}

function fetchApiAreas(city) {
  const key = String(city || '').trim().toLowerCase();
  if (!key) return Promise.resolve([]);
  if (cachedApiAreasByCity.has(key)) return Promise.resolve(cachedApiAreasByCity.get(key));
  if (!areaPromisesByCity.has(key)) {
    const p = locationsApi
      .getAreas(city)
      .then((rows) => {
        const mapped = Array.isArray(rows)
          ? rows
              .filter((r) => r?.name)
              .map((r) => ({
                name: String(r.name).trim(),
                latitude: r.latitude != null ? Number(r.latitude) : null,
                longitude: r.longitude != null ? Number(r.longitude) : null,
              }))
          : [];
        cachedApiAreasByCity.set(key, mapped);
        return mapped;
      })
      .catch(() => {
        cachedApiAreasByCity.set(key, []);
        return [];
      })
      .finally(() => {
        areaPromisesByCity.delete(key);
      });
    areaPromisesByCity.set(key, p);
  }
  return areaPromisesByCity.get(key);
}

/**
 * Merges static Pakistan location coverage with database-backed /api/locations data
 * (case-insensitive dedupe, preferring API coordinates when present) so Guided Request
 * and Search filters always expose the exact same complete city and area lists.
 */
export function mergeCityLists(staticCities, apiCities, currentCity = '') {
  const map = new Map();
  for (const name of staticCities || []) {
    const clean = String(name || '').trim();
    if (clean && !map.has(clean.toLowerCase())) map.set(clean.toLowerCase(), clean);
  }
  for (const name of apiCities || []) {
    const clean = String(name || '').trim();
    if (clean && !map.has(clean.toLowerCase())) map.set(clean.toLowerCase(), clean);
  }
  if (currentCity && !map.has(currentCity.trim().toLowerCase())) {
    map.set(currentCity.trim().toLowerCase(), currentCity.trim());
  }
  return Array.from(map.values()).sort((a, b) => a.localeCompare(b));
}

export function mergeAreaLists(staticAreas, apiAreas, currentArea = '') {
  const map = new Map();
  for (const a of staticAreas || []) {
    const clean = String(a?.name || '').trim();
    if (!clean) continue;
    map.set(clean.toLowerCase(), {
      name: clean,
      latitude: a.latitude != null ? Number(a.latitude) : null,
      longitude: a.longitude != null ? Number(a.longitude) : null,
    });
  }
  for (const a of apiAreas || []) {
    const clean = String(a?.name || '').trim();
    if (!clean) continue;
    const key = clean.toLowerCase();
    const existing = map.get(key);
    const hasApiCoords = a.latitude != null && a.longitude != null;
    map.set(key, {
      name: existing?.name || clean,
      latitude: hasApiCoords ? Number(a.latitude) : existing?.latitude ?? null,
      longitude: hasApiCoords ? Number(a.longitude) : existing?.longitude ?? null,
    });
  }
  if (currentArea && !map.has(currentArea.trim().toLowerCase())) {
    map.set(currentArea.trim().toLowerCase(), {
      name: currentArea.trim(),
      latitude: null,
      longitude: null,
    });
  }
  return Array.from(map.values()).sort((a, b) => a.name.localeCompare(b.name));
}

export function usePakistanLocations(city = '', area = '') {
  const staticCities = useMemo(() => getCities(), []);
  const staticAreas = useMemo(() => getAreasForCity(city), [city]);

  const [apiCities, setApiCities] = useState(() => cachedApiCities || []);
  const [loadingCities, setLoadingCities] = useState(() => !cachedApiCities);
  const [apiAreasState, setApiAreasState] = useState(() => {
    const key = String(city || '').trim().toLowerCase();
    return key && cachedApiAreasByCity.has(key)
      ? { key, items: cachedApiAreasByCity.get(key) }
      : { key: '', items: [] };
  });

  useEffect(() => {
    let active = true;
    fetchApiCities().then((names) => {
      if (!active) return;
      setApiCities(names);
      setLoadingCities(false);
    });
    return () => {
      active = false;
    };
  }, []);

  const cityKey = String(city || '').trim().toLowerCase();

  useEffect(() => {
    if (!cityKey) return undefined;
    let active = true;
    fetchApiAreas(city).then((items) => {
      if (!active) return;
      setApiAreasState({ key: cityKey, items });
    });
    return () => {
      active = false;
    };
  }, [city, cityKey]);

  const areas = useMemo(() => {
    const apiAreas = apiAreasState.key === cityKey ? apiAreasState.items : [];
    return mergeAreaLists(staticAreas, apiAreas, area);
  }, [staticAreas, apiAreasState, cityKey, area]);

  const loadingAreas = Boolean(cityKey) && apiAreasState.key !== cityKey;

  const cities = useMemo(
    () => mergeCityLists(staticCities, apiCities, city),
    [staticCities, apiCities, city]
  );

  return { cities, areas, loadingCities, loadingAreas };
}

export function resetLocationCacheForTests() {
  cachedApiCities = null;
  citiesPromise = null;
  cachedApiAreasByCity.clear();
  areaPromisesByCity.clear();
}
