import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import AvailyncMap from '../components/AvailyncMap.jsx';
import StarRating from '../components/StarRating.jsx';
import { ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { findAreaCoordinates, findNearestCityArea } from '../data/pakistanLocations.js';
import { usePakistanLocations } from '../utils/usePakistanLocations.js';
import { catalogueApi } from '../services/catalogueApi.js';
import { aiApi } from '../services/aiApi.js';
import { searchApi } from '../services/searchApi.js';
import { getInitials, formatPkr } from '../utils/formatters.js';

const SEARCH_CATEGORY_ALIASES = [
  { tokens: ['ac', 'aircon', 'air conditioner', 'appliance', 'fridge', 'refrigerator', 'cooling'], match: 'ac' },
  { tokens: ['electric', 'bijli', 'wiring', 'wire', 'switch', 'socket'], match: 'electric' },
  { tokens: ['plumb', 'pipe', 'leak', 'tap', 'nal', 'geyser', 'drain'], match: 'plumb' },
  { tokens: ['carpent', 'wood', 'furniture', 'door', 'cabinet'], match: 'carpent' },
  { tokens: ['mechanic', 'car', 'auto', 'bike', 'engine', 'gari'], match: 'mechanic' },
  { tokens: ['computer', 'laptop', 'pc', 'wifi', 'router', 'printer'], match: 'computer' },
  { tokens: ['tutor', 'tuition', 'teacher', 'math', 'physics'], match: 'tutor' },
  { tokens: ['design', 'logo', 'graphic', 'ui', 'ux'], match: 'design' },
  { tokens: ['tile', 'marble', 'floor', 'grout'], match: 'tile' },
  { tokens: ['paint', 'wall', 'rang', 'putty'], match: 'paint' },
];

function matchCategoryByQuery(catArr, rawQuery) {
  const q = String(rawQuery || '').trim().toLowerCase();
  if (!q || !Array.isArray(catArr) || catArr.length === 0) return null;

  // 1. Exact case-insensitive match
  const exact = catArr.find((c) => c.name.toLowerCase() === q);
  if (exact) return exact;

  // 2. Substring match
  const substr = catArr.find(
    (c) => c.name.toLowerCase().includes(q) || q.includes(c.name.toLowerCase())
  );
  if (substr) return substr;

  // 3. Deterministic keyword alias match
  const alias = SEARCH_CATEGORY_ALIASES.find((entry) =>
    entry.tokens.some((tok) =>
      new RegExp(`(^|[^a-z0-9])${tok}([^a-z0-9]|$)`).test(q) ||
      (tok.length >= 4 && q.includes(tok))
    )
  );
  if (alias) {
    return catArr.find((c) => c.name.toLowerCase().includes(alias.match)) || null;
  }

  return null;
}

function parseAmPmClarification(question) {
  const m = String(question || '').match(/Did you mean (\d{1,2}):(\d{2})\s*AM or (\d{1,2}):(\d{2})\s*PM\?/i);
  if (!m) return null;
  const h = Number(m[1]);
  const min = Number(m[2]);
  if (h < 1 || h > 12 || min < 0 || min > 59) return null;
  const amHr = h === 12 ? 0 : h;
  const pmHr = h === 12 ? 12 : h + 12;
  const pad = (n) => String(n).padStart(2, '0');
  return [
    { label: `${h}:${pad(min)} AM`, time24: `${pad(amHr)}:${pad(min)}` },
    { label: `${h}:${pad(min)} PM`, time24: `${pad(pmHr)}:${pad(min)}` },
  ];
}

function getTodayPktDateString() {
  const now = new Date(Date.now() + 5 * 60 * 60 * 1000);
  return now.toISOString().slice(0, 10);
}

export default function SearchResultsPage() {
  const [searchParams, setSearchParams] = useSearchParams();
  const [categories, setCategories] = useState([]);
  const [skills, setSkills] = useState([]);

  const [categoryId, setCategoryId] = useState(() => Number(searchParams.get('categoryId')) || '');
  const [selectedSkillIds, setSelectedSkillIds] = useState(() => {
    const raw = searchParams.get('skills');
    return raw ? raw.split(',').map(Number).filter(Boolean) : [];
  });
  const [selectedCity, setSelectedCity] = useState(() => searchParams.get('city') || '');
  const [selectedArea, setSelectedArea] = useState(() => searchParams.get('area') || '');
  const [customCoords, setCustomCoords] = useState(() => {
    const lat = Number(searchParams.get('lat'));
    const lng = Number(searchParams.get('lng'));
    if (lat && lng) return { lat, lng, label: searchParams.get('locLabel') || 'Selected location' };
    return null;
  });
  const [budget, setBudget] = useState(() => searchParams.get('budget') || '');
  const [minRating, setMinRating] = useState(() => searchParams.get('minRating') || '');
  const [radiusKm, setRadiusKm] = useState(() => searchParams.get('radiusKm') || '10');
  const [whenDate, setWhenDate] = useState(() => searchParams.get('date') || '');
  const [whenTime, setWhenTime] = useState(() => searchParams.get('time') || '');
  const [otherSkillOpen, setOtherSkillOpen] = useState(false);
  const [showMap, setShowMap] = useState(true);
  const [sortBy, setSortBy] = useState('rank');
  const mapSectionRef = useRef(null);

  const [searchOutcome, setSearchOutcome] = useState(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(null);
  const [nlqInput, setNlqInput] = useState(() => searchParams.get('nlq') || '');
  const [nlqLoading, setNlqLoading] = useState(false);
  const [nlqMeta, setNlqMeta] = useState(null);
  const [categoryQueryNotice, setCategoryQueryNotice] = useState('');
  const skipNextAutoSearchRef = useRef(false);

  const { cities, areas: cityAreas } = usePakistanLocations(selectedCity, selectedArea);

  useEffect(() => {
    const q = searchParams.get('q');
    catalogueApi
      .getCategories()
      .then((cats) => {
        const catArr = Array.isArray(cats) ? cats : [];
        setCategories(catArr);

        setCategoryId((prev) => {
          if (prev) return prev;
          if (q && catArr.length > 0) {
            const trimmedQ = q.trim();
            const looksLikeSentence =
              trimmedQ.split(/\s+/).length > 3 ||
              /\d|\b(chahiye|chahye|kharab|bje|baje|bajay|tomorrow|today|kal|aaj|under|near)\b/i.test(trimmedQ);
            if (looksLikeSentence) {
              setCategoryQueryNotice(
                `"${trimmedQ}" looks like a full description. Use the AI Natural Language search box above to understand descriptions, times, and Roman Urdu.`
              );
              return '';
            }
            const match = matchCategoryByQuery(catArr, q);
            if (match) {
              setCategoryQueryNotice('');
              return match.id;
            }
            setCategoryQueryNotice(
              `"${trimmedQ}" didn't match a service category. Choose a category below or use the AI Natural Language search box above.`
            );
          }
          return '';
        });
      })
      .catch((err) => setError(err));
  }, [searchParams]);

  useEffect(() => {
    if (!categoryId) return;
    catalogueApi
      .getCategorySkills(categoryId)
      .then((data) => setSkills(Array.isArray(data) ? data : []))
      .catch(() => setSkills([]));
  }, [categoryId]);

  const resolvedLocationFields = (() => {
    if (customCoords) {
      return { lat: customCoords.lat, lng: customCoords.lng, label: customCoords.label };
    }
    const mergedArea = cityAreas.find((a) => a.name.toLowerCase() === selectedArea.trim().toLowerCase());
    if (mergedArea && mergedArea.latitude != null && mergedArea.longitude != null) {
      return {
        lat: Number(mergedArea.latitude),
        lng: Number(mergedArea.longitude),
        label: `${mergedArea.name}, ${selectedCity}`,
      };
    }
    const coords = findAreaCoordinates(selectedCity, selectedArea);
    if (coords) {
      return { lat: coords.latitude, lng: coords.longitude, label: coords.label };
    }
    return null;
  })();

  const activeLat = resolvedLocationFields?.lat ?? null;
  const activeLng = resolvedLocationFields?.lng ?? null;
  const activeLabel = resolvedLocationFields?.label ?? null;

  const activeLocation = useMemo(() => {
    if (activeLat == null || activeLng == null) return null;
    return { lat: activeLat, lng: activeLng, label: activeLabel };
  }, [activeLat, activeLng, activeLabel]);

  const buildQueryPayload = useCallback(() => {
    if (!categoryId || !activeLocation) return null;

    let requestedStartUtc = null;
    let requestedEndUtc = null;
    if (whenDate && whenTime) {
      const start = new Date(`${whenDate}T${whenTime}:00+05:00`);
      if (!Number.isNaN(start.getTime())) {
        const end = new Date(start.getTime() + 2 * 60 * 60 * 1000);
        requestedStartUtc = start.toISOString();
        requestedEndUtc = end.toISOString();
      }
    }

    return {
      categoryId: Number(categoryId),
      requiredSkillIds: selectedSkillIds,
      customerLatitude: activeLocation.lat,
      customerLongitude: activeLocation.lng,
      searchRadiusKm: Number(radiusKm) || 10,
      requestedStartUtc,
      requestedEndUtc,
      budget: budget ? Number(budget) : null,
      minRating: minRating ? Number(minRating) : null,
      minExperienceYears: null,
      topK: 15,
    };
  }, [categoryId, activeLocation, selectedSkillIds, radiusKm, whenDate, whenTime, budget, minRating]);

  const runSearch = useCallback(async () => {
    const payload = buildQueryPayload();
    if (!payload) return;
    setLoading(true);
    setError(null);
    try {
      const res = await searchApi.search(payload);
      setSearchOutcome(res);
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  }, [buildQueryPayload]);

  useEffect(() => {
    if (categoryId && activeLocation) {
      if (skipNextAutoSearchRef.current) {
        skipNextAutoSearchRef.current = false;
        return undefined;
      }
      const id = setTimeout(() => {
        runSearch();
      }, 0);
      return () => clearTimeout(id);
    }
    return undefined;
  }, [categoryId, activeLocation, runSearch]);

  const handleApplyRelaxation = async (suggestion) => {
    const query = buildQueryPayload();
    if (!query) return;

    const ov = suggestion?.overrides || null;
    const isTimeWindow =
      suggestion?.kind === 'TimeWindow' || suggestion?.kind === 3;

    if (
      ov?.searchRadiusKm != null ||
      ov?.budget != null ||
      ov?.minRating != null ||
      isTimeWindow
    ) {
      skipNextAutoSearchRef.current = true;
    }

    if (ov?.searchRadiusKm != null) setRadiusKm(String(ov.searchRadiusKm));
    if (ov?.budget != null) setBudget(String(ov.budget));
    if (ov?.minRating != null) setMinRating(String(ov.minRating));
    if (isTimeWindow) {
      setWhenDate('');
      setWhenTime('');
    }

    setLoading(true);
    setError(null);
    try {
      if (ov && (ov.searchRadiusKm != null || ov.budget != null || ov.minRating != null)) {
        const accepted = {
          searchRadiusKm: ov.searchRadiusKm ?? null,
          budget: ov.budget ?? null,
          minRating: ov.minRating ?? null,
        };
        const res = await searchApi.searchRelaxed(query, accepted);
        setSearchOutcome(res);
      } else {
        const nextQuery = {
          ...query,
          ...(isTimeWindow ? { requestedStartUtc: null, requestedEndUtc: null } : {}),
        };
        const res = await searchApi.search(nextQuery);
        setSearchOutcome(res);
      }
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  };

  const handleApplyConstraintFix = async (constraint) => {
    const query = buildQueryPayload();
    if (!query) return;

    skipNextAutoSearchRef.current = true;
    const nextQuery = { ...query };
    if (constraint === 'Skills') {
      setSelectedSkillIds([]);
      nextQuery.requiredSkillIds = [];
    } else if (constraint === 'Budget') {
      setBudget('');
      nextQuery.budget = null;
    } else if (constraint === 'MinRating') {
      setMinRating('');
      nextQuery.minRating = null;
    } else if (constraint === 'Availability') {
      setWhenDate('');
      setWhenTime('');
      nextQuery.requestedStartUtc = null;
      nextQuery.requestedEndUtc = null;
    } else if (constraint === 'Location') {
      setRadiusKm('30');
      nextQuery.searchRadiusKm = 30;
    }

    setLoading(true);
    setError(null);
    try {
      const res = await searchApi.search(nextQuery);
      setSearchOutcome(res);
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  };

  const handleUseGps = () => {
    if (!navigator.geolocation) {
      setError('Geolocation is not supported by your browser.');
      return;
    }
    navigator.geolocation.getCurrentPosition(
      (pos) => {
        const lat = pos.coords.latitude;
        const lng = pos.coords.longitude;
        const nearest = findNearestCityArea(lat, lng);
        if (nearest) {
          setSelectedCity(nearest.city);
          setSelectedArea(nearest.area);
        }
        setCustomCoords({
          lat,
          lng,
          label: nearest ? nearest.label : 'Your current location',
        });
        setError(null);
      },
      () => setError('Unable to access your GPS location. Please choose an area instead.')
    );
  };

  const handleReset = () => {
    setCategoryId('');
    setSelectedSkillIds([]);
    setSkills([]);
    setBudget('');
    setMinRating('');
    setRadiusKm('10');
    setWhenDate('');
    setWhenTime('');
    setCustomCoords(null);
    setSelectedCity('');
    setSelectedArea('');
    setOtherSkillOpen(false);
    setSearchOutcome(null);
    setSearchParams({});
  };

  const rawResults = useMemo(() => searchOutcome?.results || [], [searchOutcome]);
  const results = useMemo(() => {
    if (sortBy === 'rank') return rawResults;
    const copy = [...rawResults];
    if (sortBy === 'rating') {
      copy.sort((a, b) => (b.provider?.rating || 0) - (a.provider?.rating || 0));
    } else if (sortBy === 'distance') {
      copy.sort((a, b) => (a.distanceKm ?? 9999) - (b.distanceKm ?? 9999));
    } else if (sortBy === 'price') {
      copy.sort((a, b) => (a.quotedPrice ?? 9999999) - (b.quotedPrice ?? 9999999));
    }
    return copy;
  }, [rawResults, sortBy]);
  const funnel = Array.isArray(searchOutcome?.stageFunnel) ? searchOutcome.stageFunnel : [];

  const runNlpSearch = useCallback(
    async (rawText) => {
      const qText = (rawText ?? nlqInput).trim();
      if (!qText) return;
      setNlqLoading(true);
      setError(null);
      try {
        const res = await aiApi.nlpSearch({
          query: qText,
          defaultCategoryId: categoryId ? Number(categoryId) : null,
          defaultCity: selectedCity || null,
          defaultArea: selectedArea || null,
          customerLatitude: activeLocation?.lat ?? null,
          customerLongitude: activeLocation?.lng ?? null,
          executeSearch: true,
        });

        const ext = res?.extracted;
        const clarificationChoices = ext?.needsClarification
          ? parseAmPmClarification(ext.clarificationQuestion)
          : null;
        setNlqMeta({
          resolutionMode: res?.resolutionMode,
          providerUsed: res?.providerUsed,
          fallbackUsed: res?.fallbackUsed,
          needsClarification: ext?.needsClarification,
          clarificationQuestion: ext?.clarificationQuestion,
          clarificationChoices,
          extractedSummary: ext
            ? [
                ext.categoryName,
                ext.areaName || ext.cityName,
                ext.budget?.maximum ? `Under PKR ${ext.budget.maximum}` : null,
                ext.requestedDate ? `${ext.requestedDate}${ext.requestedTime ? ` ${ext.requestedTime}` : ''}` : null,
              ]
                .filter(Boolean)
                .join(' · ')
            : '',
        });

        // Apply all extracted non-null filters even when time needs AM/PM clarification,
        // so the user only needs to tap AM or PM to complete the search.
        if (ext) {
          if (!ext.needsClarification && res?.searchExecuted && res?.searchResponse) {
            skipNextAutoSearchRef.current = true;
            setSearchOutcome(res.searchResponse);
          }
          if (ext.categoryId) setCategoryId(ext.categoryId);
          if (Array.isArray(ext.skillIds) && ext.skillIds.length > 0) setSelectedSkillIds(ext.skillIds);
          if (ext.cityName) setSelectedCity(ext.cityName);
          if (ext.areaName) setSelectedArea(ext.areaName);
          if (ext.latitude && ext.longitude && !ext.areaName) {
            setCustomCoords({ lat: ext.latitude, lng: ext.longitude, label: ext.locationText || ext.cityName || 'Selected location' });
          } else if (ext.areaName) {
            setCustomCoords(null);
          }
          if (ext.budget?.maximum) setBudget(String(ext.budget.maximum));
          if (ext.searchRadiusKm) setRadiusKm(String(ext.searchRadiusKm));
          if (ext.requestedDate) setWhenDate(ext.requestedDate);
          if (ext.requestedTime) setWhenTime(ext.requestedTime);
          if (ext.minRating) setMinRating(String(ext.minRating));
        }
      } catch (err) {
        setError(err);
      } finally {
        setNlqLoading(false);
      }
    },
    [nlqInput, categoryId, selectedCity, selectedArea, activeLocation]
  );

  useEffect(() => {
    const initialNlq = searchParams.get('nlq');
    if (!initialNlq) return undefined;
    const id = setTimeout(() => {
      runNlpSearch(initialNlq);
    }, 0);
    return () => clearTimeout(id);
    // run once on mount if nlq param is present
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  return (
    <div className="container-xl py-4 av-page-enter" style={{ maxWidth: 1320 }}>
      {/* Compact Header */}
      <div className="d-flex flex-wrap align-items-end justify-content-between gap-2 mb-3">
        <div>
          <h1 className="av-serif-heading h2 mb-1" style={{ color: 'var(--av-dark)' }}>
            Discover verified local pros
          </h1>
          <p className="text-muted small mb-0">
            Filter by service, location, availability, and PKR budget — or search in natural language (English / Roman Urdu).
          </p>
        </div>
      </div>

      {/* NLP Smart Search Bar */}
      <form
        onSubmit={(e) => {
          e.preventDefault();
          runNlpSearch();
        }}
        className="av-card p-2 p-sm-3 mb-3"
        style={{ borderRadius: 'var(--av-radius-md)', borderColor: 'var(--av-border-strong)' }}
      >
        <div className="d-flex flex-column flex-sm-row gap-2 align-items-stretch align-items-sm-center">
          <input
            type="text"
            className="av-input av-input-pill flex-grow-1"
            placeholder="Try: 'Electrician near Johar Town Lahore tomorrow under 3000' or 'Mujhe Gulberg mein plumber chahiye'"
            aria-label="Natural language service search"
            value={nlqInput}
            onChange={(e) => setNlqInput(e.target.value)}
          />
          <button
            type="submit"
            disabled={nlqLoading || !nlqInput.trim()}
            className="av-btn av-btn-dark av-btn-press flex-shrink-0"
          >
            {nlqLoading ? 'Understanding...' : 'AI Search →'}
          </button>
        </div>
        {nlqMeta && (
          <div className="mt-2 px-2 d-flex flex-wrap align-items-center justify-content-between gap-2 small">
            {nlqMeta.needsClarification ? (
              <div className="d-flex flex-wrap align-items-center gap-2">
                <span className="text-warning-emphasis fw-semibold">
                  Clarification needed: {nlqMeta.clarificationQuestion}
                </span>
                {Array.isArray(nlqMeta.clarificationChoices) && nlqMeta.clarificationChoices.length > 0 && (
                  <div className="d-inline-flex gap-1" role="group" aria-label="Choose AM or PM">
                    {nlqMeta.clarificationChoices.map((choice) => (
                      <button
                        key={choice.time24}
                        type="button"
                        onClick={() => {
                          setWhenDate((prev) => prev || getTodayPktDateString());
                          setWhenTime(choice.time24);
                          setNlqMeta((prev) =>
                            prev
                              ? {
                                  ...prev,
                                  needsClarification: false,
                                  clarificationQuestion: null,
                                  clarificationChoices: null,
                                  extractedSummary: [prev.extractedSummary, choice.label].filter(Boolean).join(' · '),
                                }
                              : prev
                          );
                        }}
                        className="av-btn av-btn-outline btn-sm py-0 px-2"
                        style={{ fontSize: '0.76rem' }}
                      >
                        {choice.label}
                      </button>
                    ))}
                  </div>
                )}
              </div>
            ) : (
              <span className="text-muted">
                Parsed: <strong className="text-dark">{nlqMeta.extractedSummary || 'Matched query'}</strong>
              </span>
            )}
            {nlqMeta.resolutionMode && (
              <span className="av-tag av-tag-aubergine" style={{ fontSize: '0.72rem' }}>
                {nlqMeta.resolutionMode}{nlqMeta.fallbackUsed ? ' (fallback)' : ''}
              </span>
            )}
          </div>
        )}
      </form>

      {categoryQueryNotice && (
        <div className="alert alert-info py-2 px-3 small mb-3" role="status">
          {categoryQueryNotice}
        </div>
      )}

      <div>
        {/* Modern Compact Filter Bar (No visible labels, self-explanatory fields) */}
        <div
          className="av-card p-3 mb-4"
          style={{
            borderRadius: 'var(--av-radius-lg)',
            boxShadow: 'var(--av-shadow-md)',
            borderColor: 'var(--av-border)',
          }}
        >
          <div className="row g-2 align-items-center">
            <div className="col-12 col-sm-6 col-lg-3">
              <label htmlFor="filter-category" className="visually-hidden">
                Service
              </label>
              <select
                id="filter-category"
                className="form-select av-select"
                style={{ height: 42, fontSize: '0.88rem' }}
                aria-label="Service category"
                title="Service category"
                value={categoryId}
                onChange={(e) => {
                  const nextVal = e.target.value ? Number(e.target.value) : '';
                  setCategoryId(nextVal);
                  setSelectedSkillIds([]);
                  setOtherSkillOpen(false);
                  if (!nextVal) {
                    setSkills([]);
                    setSearchOutcome(null);
                  }
                }}
              >
                <option value="">Select service...</option>
                {categories.map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))}
              </select>
            </div>

            <div className="col-6 col-sm-3 col-lg-2">
              <label htmlFor="filter-city" className="visually-hidden">
                City
              </label>
              <select
                id="filter-city"
                className="form-select av-select"
                style={{ height: 42, fontSize: '0.88rem' }}
                aria-label="City"
                title="City"
                value={selectedCity}
                onChange={(e) => {
                  setCustomCoords(null);
                  setSelectedCity(e.target.value);
                  setSelectedArea('');
                }}
              >
                <option value="">Select city...</option>
                {cities.map((c) => (
                  <option key={c} value={c}>
                    {c}
                  </option>
                ))}
              </select>
            </div>

            <div className="col-6 col-sm-3 col-lg-3">
              <label htmlFor="filter-area" className="visually-hidden">
                Area
              </label>
              <select
                id="filter-area"
                className="form-select av-select"
                style={{ height: 42, fontSize: '0.88rem' }}
                aria-label="Area"
                title="Area"
                value={customCoords ? 'gps' : selectedArea}
                disabled={!selectedCity && !customCoords}
                onChange={(e) => {
                  if (e.target.value === 'gps') return;
                  setCustomCoords(null);
                  setSelectedArea(e.target.value);
                }}
              >
                {customCoords && <option value="gps">{customCoords.label}</option>}
                <option value="">{selectedCity ? `Area in ${selectedCity}...` : 'Select area (pick city first)'}</option>
                {cityAreas.map((a) => (
                  <option key={`${selectedCity}-${a.name}`} value={a.name}>
                    {a.name}
                  </option>
                ))}
              </select>
            </div>

            <div className="col-12 col-lg-4 position-relative">
              <div className="d-flex gap-2">
                <button
                  id="filter-gps"
                  type="button"
                  onClick={handleUseGps}
                  className="av-btn av-btn-outline av-btn-press flex-fill px-3 text-nowrap"
                  style={{ height: 42, fontSize: '0.82rem' }}
                  title="Use GPS coordinates anywhere in Pakistan"
                >
                  Use my location
                </button>
                <button
                  type="button"
                  onClick={() => {
                    setShowMap(true);
                    setTimeout(() => {
                      mapSectionRef.current?.scrollIntoView({ behavior: 'smooth', block: 'center' });
                    }, 0);
                  }}
                  className="av-btn av-btn-aubergine av-btn-press flex-fill px-3 text-nowrap"
                  style={{ height: 42, fontSize: '0.82rem' }}
                  aria-expanded={showMap}
                  title="Pin or view providers on the interactive map"
                >
                  Select from map
                </button>
              </div>
            </div>
          </div>

          <div className="mt-2 pt-2 border-top" style={{ borderColor: 'var(--av-border)' }}>
            <div className="row g-2 align-items-center">
              <div className="col-12 col-sm-6 col-lg-4 col-xl-2">
                <label htmlFor="filter-budget" className="visually-hidden">
                  Max budget (PKR)
                </label>
                <input
                  id="filter-budget"
                  type="number"
                  min="0"
                  step="500"
                  placeholder="Max budget (PKR)"
                  className="av-input av-input-compact"
                  style={{ height: 42, fontSize: '0.88rem' }}
                  value={budget}
                  onChange={(e) => setBudget(e.target.value)}
                  aria-label="Maximum budget in PKR"
                  title="Maximum budget in PKR"
                />
              </div>

              <div className="col-12 col-sm-6 col-lg-4 col-xl-2">
                <label htmlFor="filter-rating" className="visually-hidden">
                  Min rating
                </label>
                <select
                  id="filter-rating"
                  className="form-select av-select av-select-compact"
                  style={{ height: 42, fontSize: '0.88rem' }}
                  aria-label="Minimum rating"
                  title="Minimum rating"
                  value={minRating}
                  onChange={(e) => setMinRating(e.target.value)}
                >
                  <option value="">Rating: Any</option>
                  <option value="4.5">Rating: 4.5+ ★</option>
                  <option value="4">Rating: 4.0+ ★</option>
                  <option value="3.5">Rating: 3.5+ ★</option>
                </select>
              </div>

              <div className="col-12 col-sm-6 col-lg-4 col-xl-2">
                <label htmlFor="filter-radius" className="visually-hidden">
                  Search radius
                </label>
                <select
                  id="filter-radius"
                  className="form-select av-select av-select-compact"
                  style={{ height: 42, fontSize: '0.88rem' }}
                  aria-label="Search radius"
                  title="Search radius"
                  value={radiusKm}
                  onChange={(e) => setRadiusKm(e.target.value)}
                >
                  <option value="5">Radius: 5 km</option>
                  <option value="10">Radius: 10 km</option>
                  <option value="20">Radius: 20 km</option>
                  <option value="50">Radius: 50 km</option>
                </select>
              </div>

              <div className="col-12 col-sm-6 col-lg-12 col-xl-6">
                <div className="row g-2">
                  <div className="col-6">
                    <label htmlFor="filter-date" className="visually-hidden">
                      Preferred date
                    </label>
                    <input
                      id="filter-date"
                      type={whenDate ? 'date' : 'text'}
                      placeholder="Preferred date"
                      onFocus={(e) => {
                        e.target.type = 'date';
                      }}
                      onBlur={(e) => {
                        if (!e.target.value) e.target.type = 'text';
                      }}
                      className="av-input av-input-compact"
                      style={{ height: 42, fontSize: '0.88rem' }}
                      value={whenDate}
                      onChange={(e) => setWhenDate(e.target.value)}
                      aria-label="Preferred date"
                      title="Preferred date"
                    />
                  </div>
                  <div className="col-6">
                    <label htmlFor="filter-time" className="visually-hidden">
                      Preferred time
                    </label>
                    <input
                      id="filter-time"
                      type={whenTime ? 'time' : 'text'}
                      placeholder="Preferred time"
                      onFocus={(e) => {
                        e.target.type = 'time';
                      }}
                      onBlur={(e) => {
                        if (!e.target.value) e.target.type = 'text';
                      }}
                      className="av-input av-input-compact"
                      style={{ height: 42, fontSize: '0.88rem' }}
                      value={whenTime}
                      onChange={(e) => setWhenTime(e.target.value)}
                      aria-label="Preferred time"
                      title="Preferred time"
                    />
                  </div>
                </div>
              </div>
            </div>

            <div className="mt-2 pt-2 border-top d-flex flex-wrap align-items-center justify-content-between gap-2" style={{ borderColor: 'var(--av-border)' }}>
              <div className="d-flex flex-wrap align-items-center gap-1">
                <span className="small fw-semibold text-muted me-1">Skills:</span>
                {skills.map((sk) => {
                  const active = selectedSkillIds.includes(sk.id);
                  return (
                    <button
                      key={sk.id}
                      type="button"
                      aria-pressed={active}
                      onClick={() =>
                        setSelectedSkillIds((prev) =>
                          prev.includes(sk.id) ? prev.filter((id) => id !== sk.id) : [...prev, sk.id]
                        )
                      }
                      className={`av-tag border py-1 ${active ? 'av-tag-aubergine' : 'bg-white text-dark'}`}
                      style={{
                        cursor: 'pointer',
                        fontSize: '0.78rem',
                        borderColor: active ? 'var(--av-aubergine)' : 'var(--av-border)',
                      }}
                    >
                      {active ? '✓ ' : '+ '}
                      {sk.name}
                    </button>
                  );
                })}

                <button
                  type="button"
                  aria-pressed={otherSkillOpen}
                  onClick={() => setOtherSkillOpen((prev) => !prev)}
                  className={`av-tag border py-1 ${otherSkillOpen ? 'av-tag-aubergine' : 'bg-white text-dark'}`}
                  style={{
                    cursor: 'pointer',
                    fontSize: '0.78rem',
                    borderColor: otherSkillOpen ? 'var(--av-aubergine)' : 'var(--av-border)',
                  }}
                >
                  {otherSkillOpen ? '✓ ' : '+ '}Other
                </button>
              </div>

              <button
                type="button"
                onClick={handleReset}
                className="btn btn-link text-decoration-none fw-semibold small ms-auto px-0 py-0"
                style={{ color: 'var(--av-coral)' }}
              >
                Reset all filters
              </button>
            </div>

            {otherSkillOpen && (
              <div className="small text-muted mt-1">
                Looking for a custom task? Leave specific skills unchecked to view all pros in this category and describe your job on their profile.
              </div>
            )}
          </div>
        </div>

      {/* Full-Width Ranked Results */}
      <div>
        <div>
          {!loading && !error && results.length > 0 && (
            <div className="d-flex flex-wrap align-items-center justify-content-between gap-2 mb-3">
              <div className="small text-muted fw-medium">
                Showing <strong className="text-dark">{results.length}</strong> ranked {results.length === 1 ? 'professional' : 'professionals'}
              </div>
              <div className="d-flex align-items-center gap-2">
                <label htmlFor="sort-results" className="small text-muted mb-0 text-nowrap">Sort by:</label>
                <select
                  id="sort-results"
                  className="form-select form-select-sm av-select"
                  style={{ width: 'auto', minWidth: 155 }}
                  value={sortBy}
                  onChange={(e) => setSortBy(e.target.value)}
                >
                  <option value="rank">Best Match</option>
                  <option value="rating">Highest Rated</option>
                  <option value="distance">Nearest</option>
                  <option value="price">Lowest Price</option>
                </select>
              </div>
            </div>
          )}
          {loading && <LoadingState message="Searching ranked providers..." />}
          <ErrorBanner error={error} onRetry={runSearch} />

          {/* Inline Interactive Map (visible by default for Find a Professional) */}
          <div
            ref={mapSectionRef}
            className="av-card p-3 mb-4 overflow-hidden min-w-0"
            data-testid="search-results-map"
          >
            <div className="d-flex flex-wrap align-items-center justify-content-between gap-2 mb-2">
              <div className="min-w-0">
                <h2 className="h6 fw-bold mb-0" style={{ color: 'var(--av-dark)' }}>
                  Service area map
                </h2>
                <p className="small text-muted mb-0">
                  {(() => {
                    const pinCount = results.filter((h) => h.provider?.latitude != null && h.provider?.longitude != null).length;
                    if (!activeLocation) return 'Click anywhere on the map to pin your location across Pakistan.';
                    if (pinCount > 0) return `Showing ${pinCount} provider ${pinCount === 1 ? 'pin' : 'pins'} near ${activeLocation.label || 'your selected location'}. Click anywhere on the map to move your pin.`;
                    return `Showing your selected search area near ${activeLocation.label || 'your location'}. Click anywhere on the map to move your pin.`;
                  })()}
                </p>
              </div>
              <button
                type="button"
                onClick={() => setShowMap((prev) => !prev)}
                className="av-btn av-btn-outline btn-sm py-1 px-3 flex-shrink-0"
                aria-expanded={showMap}
              >
                {showMap ? 'Hide map' : 'Show map'}
              </button>
            </div>
            {showMap && (
              <div style={{ minHeight: 300 }}>
                <AvailyncMap
                  center={activeLocation || { lat: 31.5204, lng: 74.3587 }}
                  zoom={activeLocation ? 12 : 10}
                  destinationPin={activeLocation}
                  onSelectDestination={({ lat, lng }) => {
                    setCustomCoords({
                      lat,
                      lng,
                      label: `Map Pin (${lat.toFixed(4)}, ${lng.toFixed(4)})`,
                    });
                  }}
                  markers={results
                    .filter((h) => h.provider?.latitude != null && h.provider?.longitude != null)
                    .map((h) => ({
                      id: h.provider.id,
                      lat: h.provider.latitude,
                      lng: h.provider.longitude,
                      title: `${h.provider.name}${h.quotedPrice != null ? ` · ${formatPkr(h.quotedPrice)}` : ''}`,
                    }))}
                  height={300}
                />
              </div>
            )}
          </div>

          {!loading && !error && (!categoryId || !activeLocation) && (
            <div className="av-card p-3 p-sm-4 p-md-5 text-center mb-4">
              <div className="mx-auto" style={{ maxWidth: 520 }}>
                <h2 className="h5 fw-bold mb-2">Select your service and location</h2>
                <p className="text-muted small mb-3 text-break">
                  Choose a service category, city, and area above — or click anywhere on the map to pin your location.
                </p>
                <Link to="/request/new" className="av-btn av-btn-aubergine av-btn-press av-btn-wrap">
                  Start guided request &rarr;
                </Link>
              </div>
            </div>
          )}

          {!loading && !error && results.length > 0 && (
            <div className="row row-cols-1 row-cols-lg-2 g-3 mb-4">
              {results.map((hit, idx) => {
                const p = hit.provider;
                if (!p) return null;
                const isTopMatch = idx === 0 && sortBy === 'rank';
                return (
                  <div key={p.id} className="col">
                    <div
                      className="bg-white border rounded-4 p-4 h-100 d-flex flex-column gap-3 av-hover-card"
                      style={{
                        borderColor: isTopMatch ? 'var(--av-aubergine)' : 'var(--av-border)',
                        boxShadow: 'var(--av-shadow-sm)',
                      }}
                    >
                      {/* Header: Avatar + Name + Rating */}
                      <div className="d-flex align-items-center justify-content-between gap-3">
                        <div className="d-flex align-items-center gap-3 min-w-0">
                          <div
                            className="av-avatar flex-shrink-0"
                            style={{
                              width: 50,
                              height: 50,
                              fontSize: '1rem',
                              backgroundColor: 'var(--av-aubergine)',
                            }}
                          >
                            {getInitials(p.name)}
                          </div>

                          <div className="min-w-0">
                            <div className="d-flex align-items-center gap-2">
                              <Link
                                to={`/providers/${p.id}`}
                                className="fw-bold text-decoration-none text-truncate"
                                style={{ color: 'var(--av-dark)', fontSize: '1.05rem' }}
                              >
                                {p.name}
                              </Link>
                            </div>
                            <div className="mt-1">
                              <StarRating rating={p.rating} count={p.reviewCount} />
                            </div>
                          </div>
                        </div>

                        <div className="flex-shrink-0 d-flex flex-wrap gap-1 justify-content-end">
                          {isTopMatch ? (
                            <span
                              className="badge rounded-pill fw-semibold px-3 py-2"
                              style={{
                                backgroundColor: 'var(--av-aubergine-soft)',
                                color: 'var(--av-aubergine)',
                                fontSize: '0.74rem',
                              }}
                            >
                              Best match
                            </span>
                          ) : hit.isRelaxed ? (
                            <span
                              className="badge rounded-pill fw-semibold px-3 py-2"
                              style={{
                                backgroundColor: 'var(--av-amber-soft)',
                                color: '#9A5B13',
                                fontSize: '0.74rem',
                              }}
                            >
                              Relaxed
                            </span>
                          ) : null}
                          {hit.isNearMissAvailability ? (
                            <span
                              className="badge rounded-pill fw-semibold px-3 py-2"
                              style={{
                                backgroundColor: '#FFF4E5',
                                color: '#9A5B13',
                                border: '1px solid #F3D19E',
                                fontSize: '0.72rem',
                              }}
                            >
                              {hit.availabilityNote || 'Nearby time slot'}
                            </span>
                          ) : null}
                        </div>
                      </div>

                      {/* Clean 3-Metric Strip */}
                      <div
                        className="row g-2 text-center rounded-3 py-2 px-1 mx-0"
                        style={{ backgroundColor: 'var(--av-cream-alt)' }}
                      >
                        <div className="col-4">
                          <div className="fw-bold text-dark" style={{ fontSize: '0.9rem' }}>
                            {Number(hit.distanceKm || 0).toFixed(1)} km
                          </div>
                          <div className="text-muted" style={{ fontSize: '0.72rem' }}>
                            Distance
                          </div>
                        </div>
                        <div className="col-4 border-start border-end" style={{ borderColor: 'var(--av-border)' }}>
                          <div className="fw-bold text-dark" style={{ fontSize: '0.9rem' }}>
                            {p.completedJobs > 0 ? p.completedJobs : 'New'}
                          </div>
                          <div className="text-muted" style={{ fontSize: '0.72rem' }}>
                            {p.completedJobs > 0 ? (p.completedJobs === 1 ? 'Job done' : 'Jobs done') : 'On Availync'}
                          </div>
                        </div>
                        <div className="col-4">
                          <div className="fw-bold text-dark" style={{ fontSize: '0.9rem' }}>
                            {p.claimedExperienceYears} yrs
                          </div>
                          <div className="text-muted" style={{ fontSize: '0.72rem' }}>
                            Experience
                          </div>
                        </div>
                      </div>

                      {/* Always-visible, clean match summary */}
                      {hit.reasons?.length > 0 && (
                        <p
                          className="mb-0 text-muted"
                          style={{ fontSize: '0.82rem', lineHeight: 1.55 }}
                        >
                          {hit.reasons.join(' · ')}
                        </p>
                      )}

                      {/* Footer: Price & CTA */}
                      <div
                        className="mt-auto pt-3 border-top d-flex align-items-center justify-content-between gap-3"
                        style={{ borderColor: 'var(--av-border)' }}
                      >
                        <div>
                          {hit.quotedPrice != null ? (
                            <div className="d-flex align-items-baseline gap-2 flex-wrap">
                              <span className="fw-bold" style={{ fontSize: '1.15rem', color: 'var(--av-dark)' }}>
                                {formatPkr(hit.quotedPrice)}
                              </span>
                              {hit.budgetStatus === 'WithinBudget' && (
                                <span className="small fw-semibold" style={{ color: 'var(--av-success)' }}>
                                  Within budget
                                </span>
                              )}
                              {(hit.budgetStatus === 'PotentiallyWithinBudget' || hit.budgetStatus === 'SlightlyAbove') && (
                                <span className="small fw-semibold" style={{ color: '#9A5B13' }}>
                                  May fit budget
                                </span>
                              )}
                            </div>
                          ) : (
                            <span className="small text-muted">Quote on request</span>
                          )}
                        </div>

                        <Link
                          to={`/providers/${p.id}`}
                          className="av-btn av-btn-aubergine av-btn-press btn-sm px-4 text-nowrap"
                        >
                          View profile
                        </Link>
                      </div>
                    </div>
                  </div>
                );
              })}
            </div>
          )}

      {!loading && !error && Boolean(categoryId && activeLocation) && results.length > 0 && funnel.length > 0 && (
        <div
          className="bg-white border rounded-4 px-4 py-3 d-flex flex-wrap align-items-center justify-content-between gap-3"
          style={{ borderColor: 'var(--av-border)', boxShadow: 'var(--av-shadow-sm)' }}
        >
          <div className="d-flex align-items-center gap-2">
            <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="var(--av-aubergine)" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
              <polygon points="22 3 2 3 10 12.46 10 19 14 21 14 12.46 22 3" />
            </svg>
            <span className="small fw-bold" style={{ color: 'var(--av-dark)' }}>
              Search funnel
            </span>
          </div>

          <div className="d-flex flex-wrap align-items-center gap-2">
            {funnel.map((bar, idx) => {
              const isLast = idx === funnel.length - 1;
              return (
                <div key={bar.stage} className="d-inline-flex align-items-center gap-2">
                  {idx > 0 && (
                    <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="var(--av-muted)" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                      <polyline points="9 18 15 12 9 6" />
                    </svg>
                  )}
                  <span
                    className="d-inline-flex align-items-center gap-2 rounded-pill ps-3 pe-1 py-1 small"
                    style={{
                      backgroundColor: isLast ? 'var(--av-aubergine)' : 'var(--av-cream-alt)',
                      color: isLast ? '#ffffff' : 'var(--av-dark)',
                      border: isLast ? '1px solid var(--av-aubergine)' : '1px solid var(--av-border)',
                    }}
                  >
                    <span className="fw-medium" style={{ fontSize: '0.8rem' }}>
                      {bar.stage}
                    </span>
                    <span
                      className="rounded-pill px-2 py-0 fw-bold"
                      style={{
                        fontSize: '0.75rem',
                        lineHeight: '1.5',
                        backgroundColor: isLast ? 'rgba(255, 255, 255, 0.2)' : '#ffffff',
                        color: isLast ? '#ffffff' : 'var(--av-aubergine)',
                      }}
                    >
                      {bar.candidatesPassed}
                    </span>
                  </span>
                </div>
              );
            })}
          </div>
        </div>
      )}

      {!loading && !error && Boolean(categoryId && activeLocation) && searchOutcome && results.length === 0 && (
        <div className="av-card p-3 p-sm-4 p-md-5 text-center text-sm-start overflow-hidden" data-testid="search-empty-state">
          <div className="mx-auto mx-sm-0" style={{ maxWidth: 720 }}>
            <h2 className="h5 fw-bold mb-2">Why no providers matched</h2>

            <div
              className="p-3 rounded-3 small mb-3 fw-medium text-break"
              style={{ backgroundColor: 'var(--av-cream-alt)', color: 'var(--av-dark)', lineHeight: 1.5 }}
            >
              {searchOutcome?.diagnosis?.explanation ||
                searchOutcome?.diagnosis?.summary ||
                'No providers matched all of your current filters.'}
            </div>

            {(() => {
              const constraintNames = (searchOutcome?.diagnosis?.limitingConstraints || []).map((c) => {
                const map = ['Category', 'Skills', 'Location', 'Availability', 'MinRating', 'MinExperience', 'Budget'];
                return typeof c === 'number' ? map[c] : c;
              });
              const suggestions = searchOutcome?.relaxationSuggestions || [];
              const hasSkillsFix = constraintNames.includes('Skills') && selectedSkillIds.length > 0;
              const hasBudgetFix = constraintNames.includes('Budget') && budget && !suggestions.some((s) => s.overrides?.budget != null);
              const hasRatingFix = constraintNames.includes('MinRating') && minRating && !suggestions.some((s) => s.overrides?.minRating != null);
              const hasTimeFix = constraintNames.includes('Availability') && whenDate && whenTime && !suggestions.some((s) => s.kind === 'TimeWindow' || s.kind === 3);
              const hasRadiusFix = constraintNames.includes('Location') && Number(radiusKm) < 30 && !suggestions.some((s) => s.overrides?.searchRadiusKm != null);

              if (suggestions.length === 0 && !hasSkillsFix && !hasBudgetFix && !hasRatingFix && !hasTimeFix && !hasRadiusFix) {
                return (
                  <div className="d-grid d-sm-flex gap-2">
                    <button type="button" onClick={handleReset} className="av-btn av-btn-aubergine av-btn-press av-btn-wrap btn-sm px-3">
                      Reset all filters
                    </button>
                  </div>
                );
              }

              return (
                <div>
                  <div className="small text-muted mb-2">Click an option below to apply that change:</div>
                  <div className="d-grid d-sm-flex flex-sm-wrap gap-2">
                    {suggestions.map((sug, idx) => (
                      <button
                        key={idx}
                        type="button"
                        onClick={() => handleApplyRelaxation(sug)}
                        className="av-btn av-btn-aubergine av-btn-press av-btn-wrap btn-sm px-3"
                      >
                        Apply: {sug.description || sug.explanation || sug.label || 'Relax requirement'}
                      </button>
                    ))}
                    {hasSkillsFix && (
                      <button
                        type="button"
                        onClick={() => handleApplyConstraintFix('Skills')}
                        className="av-btn av-btn-aubergine av-btn-press av-btn-wrap btn-sm px-3"
                      >
                        Apply: Remove skill filters
                      </button>
                    )}
                    {hasBudgetFix && (
                      <button
                        type="button"
                        onClick={() => handleApplyConstraintFix('Budget')}
                        className="av-btn av-btn-aubergine av-btn-press av-btn-wrap btn-sm px-3"
                      >
                        Apply: Remove budget limit
                      </button>
                    )}
                    {hasRatingFix && (
                      <button
                        type="button"
                        onClick={() => handleApplyConstraintFix('MinRating')}
                        className="av-btn av-btn-aubergine av-btn-press av-btn-wrap btn-sm px-3"
                      >
                        Apply: Show providers of any rating
                      </button>
                    )}
                    {hasTimeFix && (
                      <button
                        type="button"
                        onClick={() => handleApplyConstraintFix('Availability')}
                        className="av-btn av-btn-aubergine av-btn-press av-btn-wrap btn-sm px-3"
                      >
                        Apply: Search any available time
                      </button>
                    )}
                    {hasRadiusFix && (
                      <button
                        type="button"
                        onClick={() => handleApplyConstraintFix('Location')}
                        className="av-btn av-btn-aubergine av-btn-press av-btn-wrap btn-sm px-3"
                      >
                        Apply: Widen radius to 30 km
                      </button>
                    )}
                  </div>
                </div>
              );
            })()}
          </div>
        </div>
      )}
        </div>
      </div>
      </div>
    </div>
  );
}
