import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import AvailyncMap from '../components/AvailyncMap.jsx';
import StarRating from '../components/StarRating.jsx';
import { ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { findAreaCoordinates, getAreasForCity, getCities } from '../data/pakistanLocations.js';
import { catalogueApi } from '../services/catalogueApi.js';
import { searchApi } from '../services/searchApi.js';
import { getInitials, formatPkr } from '../utils/formatters.js';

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

  const [searchOutcome, setSearchOutcome] = useState(null);
  const [showMap, setShowMap] = useState(false);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(null);
  const skipNextAutoSearchRef = useRef(false);

  const cities = useMemo(() => getCities(), []);
  const cityAreas = useMemo(() => getAreasForCity(selectedCity), [selectedCity]);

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
            const match = catArr.find((c) => c.name.toLowerCase().includes(q.toLowerCase()));
            if (match) return match.id;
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

  const activeLocation = useMemo(() => {
    if (customCoords) return customCoords;
    const coords = findAreaCoordinates(selectedCity, selectedArea);
    if (coords) {
      return { lat: coords.latitude, lng: coords.longitude, label: coords.label };
    }
    return null;
  }, [customCoords, selectedCity, selectedArea]);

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
        setCustomCoords({
          lat: pos.coords.latitude,
          lng: pos.coords.longitude,
          label: 'Your current location',
        });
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
    setSearchOutcome(null);
    setSearchParams({});
  };

  const activeCategoryName =
    categories.find((c) => Number(c.id) === Number(categoryId))?.name || '';
  const results = searchOutcome?.results || [];
  const funnel = Array.isArray(searchOutcome?.stageFunnel) ? searchOutcome.stageFunnel : [];
  const maxFunnel =
    funnel.length > 0 ? Math.max(...funnel.map((f) => f.candidatesPassed || 0), 1) : 1;

  return (
    <div className="container py-4 av-page-enter" style={{ maxWidth: 960 }}>
      <h1 className="h2 fw-bold mb-3">
        {activeCategoryName
          ? `Best ${activeCategoryName} pros${activeLocation ? ` near ${activeLocation.label}` : ''}`
          : 'Find a trusted professional'}
      </h1>

      <div className="d-flex flex-wrap align-items-center gap-2 mb-3">
        <select
          className="av-filter-pill"
          aria-label="Service category"
          value={categoryId}
          onChange={(e) => {
            const nextVal = e.target.value ? Number(e.target.value) : '';
            setCategoryId(nextVal);
            setSelectedSkillIds([]);
            if (!nextVal) {
              setSkills([]);
              setSearchOutcome(null);
            }
          }}
        >
          <option value="">Select service category</option>
          {categories.map((c) => (
            <option key={c.id} value={c.id}>
              {c.name}
            </option>
          ))}
        </select>

        <select
          className="av-filter-pill"
          aria-label="City"
          value={selectedCity}
          onChange={(e) => {
            setCustomCoords(null);
            setSelectedCity(e.target.value);
            setSelectedArea('');
          }}
        >
          <option value="">Select city</option>
          {cities.map((c) => (
            <option key={c} value={c}>
              {c}
            </option>
          ))}
        </select>

        <select
          className="av-filter-pill"
          aria-label="Area"
          value={customCoords ? 'gps' : selectedArea}
          disabled={!selectedCity && !customCoords}
          onChange={(e) => {
            if (e.target.value === 'gps') return;
            setCustomCoords(null);
            setSelectedArea(e.target.value);
          }}
        >
          {customCoords && <option value="gps">{customCoords.label}</option>}
          <option value="">{selectedCity ? `Select area in ${selectedCity}` : 'Select city first'}</option>
          {cityAreas.map((a) => (
            <option key={`${selectedCity}-${a.name}`} value={a.name}>
              {a.name}
            </option>
          ))}
        </select>

        <button
          type="button"
          onClick={handleUseGps}
          className="av-filter-pill av-btn-press"
          title="Use GPS coordinates anywhere in Pakistan"
        >
          Use my location
        </button>

        <input
          type="number"
          min="0"
          step="500"
          placeholder="Budget (PKR)"
          className="av-filter-pill"
          style={{ width: 135 }}
          value={budget}
          onChange={(e) => setBudget(e.target.value)}
          aria-label="Maximum budget in PKR"
        />

        <select
          className="av-filter-pill"
          aria-label="Minimum rating"
          value={minRating}
          onChange={(e) => setMinRating(e.target.value)}
        >
          <option value="">Rating: any</option>
          <option value="4.5">4.5+ stars</option>
          <option value="4">4.0+ stars</option>
          <option value="3.5">3.5+ stars</option>
        </select>

        <select
          className="av-filter-pill"
          aria-label="Search radius"
          value={radiusKm}
          onChange={(e) => setRadiusKm(e.target.value)}
        >
          <option value="5">Radius: 5 km</option>
          <option value="10">Radius: 10 km</option>
          <option value="20">Radius: 20 km</option>
          <option value="50">Radius: 50 km</option>
        </select>

        <button
          type="button"
          onClick={handleReset}
          className="btn btn-link text-decoration-none fw-semibold small"
          style={{ color: 'var(--av-coral)' }}
        >
          Reset
        </button>
      </div>

      <div className="d-flex flex-wrap align-items-center gap-2 mb-4">
        <input
          type="date"
          className="av-filter-pill"
          value={whenDate}
          onChange={(e) => setWhenDate(e.target.value)}
          aria-label="Preferred date"
        />
        <input
          type="time"
          className="av-filter-pill"
          value={whenTime}
          onChange={(e) => setWhenTime(e.target.value)}
          aria-label="Preferred time"
        />
        {skills.slice(0, 6).map((sk) => {
          const active = selectedSkillIds.includes(sk.id);
          return (
            <button
              key={sk.id}
              type="button"
              onClick={() =>
                setSelectedSkillIds((prev) =>
                  prev.includes(sk.id) ? prev.filter((id) => id !== sk.id) : [...prev, sk.id]
                )
              }
              className={`av-tag border ${active ? 'av-tag-aubergine' : 'bg-white text-dark'}`}
              style={{ cursor: 'pointer' }}
            >
              {sk.name}
            </button>
          );
        })}
      </div>

      <div className="av-card p-3 px-4 mb-4 d-flex flex-wrap align-items-center justify-content-between gap-3">
        <div>
          <span className="fw-bold">Not sure who to pick?</span>{' '}
          <span className="text-muted">Compare ranked reasons and request an estimate from your top match.</span>
        </div>
        <div className="d-flex align-items-center gap-2">
          <button
            type="button"
            onClick={() => setShowMap((v) => !v)}
            className="av-btn av-btn-outline av-btn-press btn-sm px-3"
          >
            {showMap ? 'Hide map' : 'Show map'}
          </button>
          <button type="button" onClick={runSearch} className="av-btn av-btn-aubergine av-btn-press btn-sm px-4">
            Refresh matches
          </button>
        </div>
      </div>

      {showMap && (
        <div className="av-card p-3 mb-4">
          <div className="d-flex flex-wrap align-items-center justify-content-between gap-2 mb-2">
            <div className="small text-muted">
              Click anywhere on the map to pin your exact service destination.
            </div>
            {activeLocation && (
              <span className="av-badge av-badge-aubergine">Destination: {activeLocation.label}</span>
            )}
          </div>
          <AvailyncMap
            center={activeLocation || { lat: 31.5204, lng: 74.3587 }}
            zoom={activeLocation ? 13 : 11}
            destinationPin={activeLocation}
            onSelectDestination={({ lat, lng }) =>
              setCustomCoords({ lat, lng, label: `Pinned (${lat.toFixed(4)}, ${lng.toFixed(4)})` })
            }
            markers={results
              .filter((h) => h.provider?.latitude != null && h.provider?.longitude != null)
              .map((h) => ({
                id: h.provider.id,
                lat: h.provider.latitude,
                lng: h.provider.longitude,
                title: `${h.provider.name}${h.quotedPrice != null ? ` · ${formatPkr(h.quotedPrice)}` : ''}`,
              }))}
            height={340}
          />
        </div>
      )}

      {loading && <LoadingState message="Searching ranked providers..." />}
      <ErrorBanner error={error} onRetry={runSearch} />

      {!loading && !error && (!categoryId || !activeLocation) && (
        <div className="av-card p-4 p-md-5 text-center mb-4">
          <h2 className="h5 fw-bold mb-2">Select your service and location</h2>
          <p className="text-muted small mb-3">
            Choose a service category, city, and area above — or use our step-by-step guided request flow.
          </p>
          <Link to="/request/new" className="av-btn av-btn-aubergine av-btn-press">
            Start guided request &rarr;
          </Link>
        </div>
      )}

      {!loading && !error && results.length > 0 && (
        <div className="d-flex flex-column gap-3 mb-4">
          {results.map((hit) => {
            const p = hit.provider;
            if (!p) return null;
            return (
              <div key={p.id} className="av-card av-hover-card p-4">
                <div className="d-flex flex-column flex-md-row gap-3">
                  <div className="av-avatar" style={{ width: 64, height: 64, fontSize: '1.25rem' }}>
                    {getInitials(p.name)}
                  </div>

                  <div className="flex-grow-1">
                    <div className="d-flex flex-wrap align-items-start justify-content-between gap-2">
                      <div>
                        <Link
                          to={`/providers/${p.id}`}
                          className="h5 fw-bold text-decoration-none mb-1 d-inline-block"
                          style={{ color: 'var(--av-dark)' }}
                        >
                          {p.name}
                        </Link>
                        <div className="mb-2">
                          <StarRating rating={p.rating} count={p.reviewCount} />
                        </div>
                      </div>
                      <Link to={`/providers/${p.id}`} className="av-btn av-btn-aubergine av-btn-press btn-sm px-4">
                        View profile
                      </Link>
                    </div>

                    <div className="d-flex flex-wrap gap-2 mb-2">
                      {hit.budgetStatus && (
                        <span
                          className={`av-tag ${
                            hit.budgetStatus === 'WithinBudget' ? 'av-tag-aubergine' : 'av-tag-amber'
                          }`}
                        >
                          {hit.budgetStatus === 'WithinBudget'
                            ? 'Within budget'
                            : hit.budgetStatus === 'PotentiallyWithinBudget' || hit.budgetStatus === 'SlightlyAbove'
                              ? 'May fit budget'
                              : hit.budgetStatus}
                        </span>
                      )}
                      {hit.quotedPrice != null && (
                        <span className="av-tag av-tag-cream">From {formatPkr(hit.quotedPrice)}</span>
                      )}
                      {hit.isRelaxed && (
                        <span className="av-tag av-tag-amber">Relaxed match</span>
                      )}
                    </div>

                    <div className="small text-muted mb-2">
                      {p.completedJobs} Availync {p.completedJobs === 1 ? 'job' : 'jobs'} &middot; {Number(hit.distanceKm || 0).toFixed(1)} km away &middot;{' '}
                      {p.claimedExperienceYears} yrs experience
                    </div>

                    {hit.reasons?.length > 0 && (
                      <div
                        className="p-2 px-3 rounded-3 small"
                        style={{ backgroundColor: 'var(--av-cream-alt)', color: 'var(--av-dark)' }}
                      >
                        <span className="fw-semibold">Why this rank:</span> {hit.reasons.join(' · ')}
                      </div>
                    )}
                  </div>
                </div>
              </div>
            );
          })}
        </div>
      )}

      {!loading && !error && Boolean(categoryId && activeLocation) && results.length > 0 && funnel.length > 0 && (
        <div className="av-card p-4">
          <h2 className="h6 fw-bold mb-2">Search funnel breakdown</h2>
          <div className="mb-1">
            <div className="small text-muted mb-2">
              {funnel.map((f, idx) => (
                <span key={f.stage}>
                  {idx > 0 && ' → '}
                  {f.stage} {f.candidatesPassed}
                </span>
              ))}
            </div>
            <div className="d-flex flex-column gap-2">
              {funnel.map((bar) => (
                <div
                  key={bar.stage}
                  style={{
                    height: 8,
                    width: `${Math.max(4, Math.round(((bar.candidatesPassed || 0) / maxFunnel) * 100))}%`,
                    backgroundColor: 'var(--av-coral)',
                    borderRadius: 'var(--av-radius-pill)',
                  }}
                  title={`${bar.stage}: ${bar.candidatesPassed}`}
                />
              ))}
            </div>
          </div>
        </div>
      )}

      {!loading && !error && Boolean(categoryId && activeLocation) && searchOutcome && results.length === 0 && (
        <div className="av-card p-4">
          <h2 className="h6 fw-bold mb-2">Why no providers matched</h2>

          <div
            className="p-3 rounded-3 small mb-3 fw-medium"
            style={{ backgroundColor: 'var(--av-cream-alt)', color: 'var(--av-dark)' }}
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
                <button type="button" onClick={handleReset} className="av-btn av-btn-aubergine av-btn-press btn-sm">
                  Reset all filters
                </button>
              );
            }

            return (
              <div>
                <div className="small text-muted mb-2">Click an option below to apply that change:</div>
                <div className="d-flex flex-wrap gap-2">
                  {suggestions.map((sug, idx) => (
                    <button
                      key={idx}
                      type="button"
                      onClick={() => handleApplyRelaxation(sug)}
                      className="av-btn av-btn-aubergine av-btn-press btn-sm"
                    >
                      Apply: {sug.description || sug.explanation || sug.label || 'Relax requirement'}
                    </button>
                  ))}
                  {hasSkillsFix && (
                    <button
                      type="button"
                      onClick={() => handleApplyConstraintFix('Skills')}
                      className="av-btn av-btn-aubergine av-btn-press btn-sm"
                    >
                      Apply: Remove skill filters
                    </button>
                  )}
                  {hasBudgetFix && (
                    <button
                      type="button"
                      onClick={() => handleApplyConstraintFix('Budget')}
                      className="av-btn av-btn-aubergine av-btn-press btn-sm"
                    >
                      Apply: Remove budget limit
                    </button>
                  )}
                  {hasRatingFix && (
                    <button
                      type="button"
                      onClick={() => handleApplyConstraintFix('MinRating')}
                      className="av-btn av-btn-aubergine av-btn-press btn-sm"
                    >
                      Apply: Show providers of any rating
                    </button>
                  )}
                  {hasTimeFix && (
                    <button
                      type="button"
                      onClick={() => handleApplyConstraintFix('Availability')}
                      className="av-btn av-btn-aubergine av-btn-press btn-sm"
                    >
                      Apply: Search any available time
                    </button>
                  )}
                  {hasRadiusFix && (
                    <button
                      type="button"
                      onClick={() => handleApplyConstraintFix('Location')}
                      className="av-btn av-btn-aubergine av-btn-press btn-sm"
                    >
                      Apply: Widen radius to 30 km
                    </button>
                  )}
                </div>
              </div>
            );
          })()}
        </div>
      )}
    </div>
  );
}
