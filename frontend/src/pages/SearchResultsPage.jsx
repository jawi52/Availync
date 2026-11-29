import { useCallback, useEffect, useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import StarRating from '../components/StarRating.jsx';
import { EmptyState, ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { catalogueApi } from '../services/catalogueApi.js';
import { searchApi } from '../services/searchApi.js';
import { getInitials, formatPkr } from '../utils/formatters.js';

export default function SearchResultsPage() {
  const [searchParams, setSearchParams] = useSearchParams();
  const [categories, setCategories] = useState([]);
  const [areas, setAreas] = useState([]);
  const [skills, setSkills] = useState([]);

  const [categoryId, setCategoryId] = useState(() => Number(searchParams.get('categoryId')) || '');
  const [selectedSkillIds, setSelectedSkillIds] = useState(() => {
    const raw = searchParams.get('skills');
    return raw ? raw.split(',').map(Number).filter(Boolean) : [];
  });
  const [selectedAreaId, setSelectedAreaId] = useState('');
  const [customCoords, setCustomCoords] = useState(null); // { lat, lng, label }
  const [budget, setBudget] = useState('');
  const [minRating, setMinRating] = useState('');
  const [radiusKm, setRadiusKm] = useState('10');
  const [whenDate, setWhenDate] = useState('');
  const [whenTime, setWhenTime] = useState('');

  const [searchOutcome, setSearchOutcome] = useState(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(null);

  useEffect(() => {
    const q = searchParams.get('q');
    Promise.all([catalogueApi.getCategories(), catalogueApi.getAreas()])
      .then(([cats, areaList]) => {
        const catArr = Array.isArray(cats) ? cats : [];
        const areaArr = Array.isArray(areaList) ? areaList : [];
        setCategories(catArr);
        setAreas(areaArr);

        setCategoryId((prev) => {
          if (prev) return prev;
          if (q && catArr.length > 0) {
            const match = catArr.find((c) => c.name.toLowerCase().includes(q.toLowerCase()));
            if (match) return match.id;
          }
          return catArr.length > 0 ? catArr[0].id : '';
        });

        setSelectedAreaId((prev) => prev || (areaArr.length > 0 ? String(areaArr[0].id) : ''));
      })
      .catch((err) => setError(err));
  }, [searchParams]);

  useEffect(() => {
    if (!categoryId) {
      return;
    }
    catalogueApi
      .getCategorySkills(categoryId)
      .then((data) => setSkills(Array.isArray(data) ? data : []))
      .catch(() => setSkills([]));
  }, [categoryId]);

  const activeLocation = useMemo(() => {
    if (customCoords) return customCoords;
    const found = areas.find((a) => String(a.id) === String(selectedAreaId));
    if (found) {
      return { lat: found.latitude, lng: found.longitude, label: found.name };
    }
    return null;
  }, [customCoords, areas, selectedAreaId]);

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
    setLoading(true);
    setError(null);
    try {
      const accepted = {
        searchRadiusKm: suggestion.newRadiusKm ?? suggestion.suggestedRadiusKm ?? null,
        budget: suggestion.newBudget ?? suggestion.suggestedBudget ?? null,
        minRating: suggestion.newMinRating ?? null,
      };
      const res = await searchApi.searchRelaxed(query, accepted);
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
    setSelectedSkillIds([]);
    setBudget('');
    setMinRating('');
    setRadiusKm('10');
    setWhenDate('');
    setWhenTime('');
    setCustomCoords(null);
    if (areas.length > 0) setSelectedAreaId(String(areas[0].id));
    setSearchParams(categoryId ? { categoryId: String(categoryId) } : {});
  };

  const activeCategoryName =
    categories.find((c) => Number(c.id) === Number(categoryId))?.name || 'Service';
  const results = searchOutcome?.results || [];
  const funnel = Array.isArray(searchOutcome?.stageFunnel) ? searchOutcome.stageFunnel : [];
  const maxFunnel =
    funnel.length > 0 ? Math.max(...funnel.map((f) => f.candidatesPassed || 0), 1) : 1;

  return (
    <div className="container py-4 av-page-enter" style={{ maxWidth: 960 }}>
      <h1 className="h2 fw-bold mb-3">
        Best {activeCategoryName} pros near {activeLocation?.label || 'Pakistan'}
      </h1>

      {/* Filter Pills Row matching PDF Page 3 */}
      <div className="d-flex flex-wrap align-items-center gap-2 mb-3">
        <select
          className="av-filter-pill"
          aria-label="Service category"
          value={categoryId}
          onChange={(e) => {
            setCategoryId(Number(e.target.value));
            setSelectedSkillIds([]);
          }}
        >
          {categories.map((c) => (
            <option key={c.id} value={c.id}>
              {c.name}
            </option>
          ))}
        </select>

        <select
          className="av-filter-pill"
          aria-label="Area"
          value={customCoords ? 'gps' : selectedAreaId}
          onChange={(e) => {
            if (e.target.value === 'gps') return;
            setCustomCoords(null);
            setSelectedAreaId(e.target.value);
          }}
        >
          {customCoords && <option value="gps">{customCoords.label}</option>}
          {areas.map((a) => (
            <option key={a.id} value={a.id}>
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

      {/* Optional date/time & skills bar */}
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

      {/* Top banner */}
      <div className="av-card p-3 px-4 mb-4 d-flex flex-wrap align-items-center justify-content-between gap-3">
        <div>
          <span className="fw-bold">Not sure who to pick?</span>{' '}
          <span className="text-muted">Compare ranked reasons and request an estimate from your top match.</span>
        </div>
        <button type="button" onClick={runSearch} className="av-btn av-btn-aubergine av-btn-press btn-sm px-4">
          Refresh matches
        </button>
      </div>

      {loading && <LoadingState message="Searching ranked providers..." />}
      <ErrorBanner error={error} onRetry={runSearch} />

      {/* Results List */}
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
                            : hit.budgetStatus === 'SlightlyAbove'
                              ? 'May be within budget'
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
                      {p.completedJobs} Availync jobs &middot; {Number(hit.distanceKm || 0).toFixed(1)} km away &middot;{' '}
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

      {/* Why not found / Funnel Card matching PDF Page 3 */}
      {!loading && !error && (results.length === 0 || funnel.length > 0) && (
        <div className="av-card p-4">
          <h2 className="h6 fw-bold mb-2">
            {results.length === 0 ? 'Why not found?' : 'Search funnel breakdown'}
          </h2>

          {funnel.length > 0 && (
            <div className="mb-3">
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
          )}

          {searchOutcome?.diagnosis?.summary && (
            <div
              className="p-2 px-3 rounded-3 small mb-3"
              style={{ backgroundColor: 'var(--av-cream-alt)' }}
            >
              {searchOutcome.diagnosis.summary}
            </div>
          )}

          {searchOutcome?.relaxationSuggestions?.length > 0 && (
            <div>
              <div className="d-flex flex-wrap gap-2 mb-2">
                {searchOutcome.relaxationSuggestions.map((sug, idx) => (
                  <button
                    key={idx}
                    type="button"
                    onClick={() => handleApplyRelaxation(sug)}
                    className="av-btn av-btn-outline av-btn-press btn-sm"
                  >
                    {sug.description || sug.label || 'Relax requirement'}
                  </button>
                ))}
              </div>
              <div className="small text-muted">Nothing changes until you click.</div>
            </div>
          )}

          {results.length === 0 && !searchOutcome?.relaxationSuggestions?.length && (
            <EmptyState
              title="No matching providers found"
              description="Try widening your radius, adjusting your budget, or removing skill filters."
              action={
                <button type="button" onClick={handleReset} className="av-btn av-btn-aubergine av-btn-press">
                  Reset filters
                </button>
              }
            />
          )}
        </div>
      )}
    </div>
  );
}
