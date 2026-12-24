import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import LocationSelector from '../components/LocationSelector.jsx';
import { ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { findAreaCoordinates, findNearestCityArea } from '../data/pakistanLocations.js';
import { catalogueApi } from '../services/catalogueApi.js';
import { providersApi } from '../services/providersApi.js';
import { searchApi } from '../services/searchApi.js';
import { formatPkr, getInitials, toUtcIsoWholeSeconds } from '../utils/formatters.js';

export default function TeamBuilderPage() {
  const [categories, setCategories] = useState([]);
  const [selectedCategoryIds, setSelectedCategoryIds] = useState([]);

  const [locationMode, setLocationMode] = useState('area');
  const [selectedCity, setSelectedCity] = useState('');
  const [selectedArea, setSelectedArea] = useState('');
  const [latitude, setLatitude] = useState('');
  const [longitude, setLongitude] = useState('');

  const [radiusKm, setRadiusKm] = useState('15');
  const [budget, setBudget] = useState('');
  const [whenDate, setWhenDate] = useState('');
  const [whenTime, setWhenTime] = useState('');

  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(null);
  const [result, setResult] = useState(null);
  const [providerDetails, setProviderDetails] = useState({});

  useEffect(() => {
    catalogueApi
      .getCategories()
      .then((data) => setCategories(Array.isArray(data) ? data : []))
      .catch(() => setCategories([]));
  }, []);

  const toggleCategory = (id) => {
    setSelectedCategoryIds((prev) =>
      prev.includes(id) ? prev.filter((x) => x !== id) : [...prev, id]
    );
  };

  const handleUseGps = () => {
    if (!navigator.geolocation) {
      setError('Geolocation is not supported in this browser.');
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
        setLocationMode('coords');
        setLatitude(lat.toFixed(6));
        setLongitude(lng.toFixed(6));
        setError(null);
      },
      () => setError('Unable to retrieve GPS coordinates. Select your city and area instead.')
    );
  };

  const handleSubmit = async (e) => {
    e.preventDefault();
    setError(null);
    setResult(null);

    if (selectedCategoryIds.length < 2) {
      setError('Select at least two service categories to build a project team.');
      return;
    }

    let lat = null;
    let lng = null;
    if (locationMode === 'coords') {
      lat = Number(latitude);
      lng = Number(longitude);
    } else {
      const coords = findAreaCoordinates(selectedCity, selectedArea);
      if (coords) {
        lat = coords.latitude;
        lng = coords.longitude;
      }
    }

    if (!lat || !lng) {
      setError('Please select your city and area, or use your GPS location.');
      return;
    }

    let requestedStartUtc = null;
    let requestedEndUtc = null;
    if (whenDate && whenTime) {
      requestedStartUtc = toUtcIsoWholeSeconds(whenDate, whenTime);
      const [h, m] = whenTime.split(':').map(Number);
      const endH = String(Math.min(23, h + 2)).padStart(2, '0');
      requestedEndUtc = toUtcIsoWholeSeconds(whenDate, `${endH}:${String(m).padStart(2, '0')}`);
    }

    setLoading(true);
    try {
      const res = await searchApi.buildTeam({
        requiredCategoryIds: selectedCategoryIds.map(Number),
        customerLatitude: lat,
        customerLongitude: lng,
        searchRadiusKm: Number(radiusKm) || 15,
        requestedStartUtc,
        requestedEndUtc,
        budget: budget ? Number(budget) : null,
      });
      setResult(res);

      const members = Array.isArray(res?.team) ? res.team : [];
      if (members.length > 0) {
        const fetched = await Promise.all(
          members.map((m) =>
            providersApi
              .getPublicProvider(m.providerId)
              .then((p) => [m.providerId, p])
              .catch(() => [m.providerId, null])
          )
        );
        setProviderDetails(Object.fromEntries(fetched));
      } else {
        setProviderDetails({});
      }
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  };

  const categoryNameById = (catId) =>
    categories.find((c) => Number(c.id) === Number(catId))?.name || `Category #${catId}`;

  return (
    <div className="container py-5 av-page-enter" style={{ maxWidth: 960 }}>
      <div className="mb-4">
        <span className="text-uppercase fw-bold small" style={{ color: 'var(--av-coral)', letterSpacing: '0.08em' }}>
          MULTI-SERVICE PROJECTS
        </span>
        <h1 className="av-serif-heading h2 mt-1 mb-2" style={{ color: 'var(--av-dark)' }}>
          Build your project team
        </h1>
        <p className="text-muted mb-0">
          Combine multiple services for a bigger job and let Availync assemble a local provider team within your area and budget.
        </p>
      </div>

      <form onSubmit={handleSubmit} className="av-card-lg p-4 p-md-5 mb-4">
        <div className="mb-4">
          <label className="form-label small fw-bold d-block mb-2">
            1. Select 2 or more service categories *
          </label>
          <div className="d-flex flex-wrap gap-2">
            {categories.map((cat) => {
              const checked = selectedCategoryIds.includes(cat.id);
              return (
                <button
                  key={cat.id}
                  type="button"
                  onClick={() => toggleCategory(cat.id)}
                  className={`av-tag border px-3 py-2 ${
                    checked ? 'av-tag-aubergine' : 'bg-white text-dark'
                  }`}
                  style={{ cursor: 'pointer' }}
                >
                  {checked ? '✓ ' : ''}
                  {cat.name}
                </button>
              );
            })}
          </div>
        </div>

        <div className="mb-4">
          <div className="d-flex align-items-center justify-content-between mb-2">
            <span className="small fw-bold">2. Project location *</span>
            <button
              type="button"
              onClick={handleUseGps}
              className="btn btn-link btn-sm p-0 text-decoration-none fw-semibold"
              style={{ color: 'var(--av-coral)' }}
            >
              Use my GPS location
            </button>
          </div>
          <LocationSelector
            city={selectedCity}
            area={selectedArea}
            required
            onChange={(loc) => {
              setLocationMode('area');
              setSelectedCity(loc.city);
              setSelectedArea(loc.area);
            }}
          />
          {locationMode === 'coords' && latitude && longitude && (
            <div className="small text-muted mt-2">
              Using GPS coordinates: {latitude}, {longitude}
            </div>
          )}
        </div>

        <div className="row g-3 mb-4">
          <div className="col-6 col-md-3">
            <label htmlFor="tb-radius" className="form-label small fw-semibold">
              Radius
            </label>
            <select
              id="tb-radius"
              className="form-select av-select av-select-pill"
              value={radiusKm}
              onChange={(e) => setRadiusKm(e.target.value)}
            >
              <option value="5">5 km</option>
              <option value="10">10 km</option>
              <option value="15">15 km</option>
              <option value="25">25 km</option>
              <option value="50">50 km</option>
            </select>
          </div>
          <div className="col-6 col-md-3">
            <label htmlFor="tb-budget" className="form-label small fw-semibold">
              Max budget (PKR)
            </label>
            <input
              id="tb-budget"
              type="number"
              min="0"
              step="500"
              placeholder="Optional"
              className="av-input av-input-pill"
              value={budget}
              onChange={(e) => setBudget(e.target.value)}
            />
          </div>
          <div className="col-6 col-md-3">
            <label htmlFor="tb-date" className="form-label small fw-semibold">
              Preferred date
            </label>
            <input
              id="tb-date"
              type="date"
              className="av-input av-input-pill"
              value={whenDate}
              onChange={(e) => setWhenDate(e.target.value)}
            />
          </div>
          <div className="col-6 col-md-3">
            <label htmlFor="tb-time" className="form-label small fw-semibold">
              Start time (PKT)
            </label>
            <input
              id="tb-time"
              type="time"
              className="av-input av-input-pill"
              value={whenTime}
              onChange={(e) => setWhenTime(e.target.value)}
            />
          </div>
        </div>

        <ErrorBanner error={error} className="mb-3" />

        <button
          type="submit"
          disabled={loading}
          className="av-btn av-btn-aubergine av-btn-press px-4"
        >
          {loading ? 'Building team...' : 'Build my project team'}
        </button>
      </form>

      {loading && <LoadingState message="Finding the best provider combination..." />}

      {!loading && result && (
        <div className="av-card overflow-hidden">
          <div className="av-card-gradient p-4 d-flex flex-wrap align-items-center justify-content-between gap-3" style={{ borderRadius: 0 }}>
            <div>
              <div className="small opacity-75">
                {result.team?.length || 0} {result.team?.length === 1 ? 'specialist' : 'specialists'} matched
              </div>
              <h2 className="av-serif-heading h4 mb-1 mt-1 text-white">Suggested team</h2>
              <p className="small mb-0 opacity-75">{result.explanation}</p>
            </div>
            <div className="text-end">
              <div className="small opacity-75">Estimated total</div>
              <div className="h3 fw-bold mb-0 text-white">
                {formatPkr(result.totalEstimatedCost)}
              </div>
            </div>
          </div>
          <div className="p-4 p-md-5">

          {result.uncovered?.length > 0 && (
            <div className="alert alert-warning small">
              Not currently covered in this area/radius:{' '}
              {result.uncovered
                .map((item) => {
                  const catId = typeof item === 'object' && item !== null ? item.categoryId : item;
                  return categoryNameById(catId);
                })
                .join(', ')}
            </div>
          )}

          {result.team?.length > 0 ? (
            <div className="d-flex flex-column gap-3 mt-3">
              {result.team.map((member) => {
                const profile = providerDetails[member.providerId];
                const name = profile?.displayName || profile?.name || `Provider #${member.providerId}`;
                return (
                  <div key={member.providerId} className="av-card p-3 p-md-4 d-flex flex-wrap align-items-center justify-content-between gap-3">
                    <div className="d-flex align-items-center gap-3">
                      <div className="av-avatar">{getInitials(name)}</div>
                      <div>
                        <h3 className="h6 fw-bold mb-1">{name}</h3>
                        <div className="d-flex flex-wrap gap-2 small">
                          {(member.covers || []).map((c) => (
                            <span key={c.categoryId} className="av-tag av-tag-cream">
                              {categoryNameById(c.categoryId)} &middot; {formatPkr(c.estimatedListingCost)}
                            </span>
                          ))}
                        </div>
                      </div>
                    </div>

                    <div className="d-flex align-items-center gap-3">
                      <div className="fw-bold">{formatPkr(member.estimatedPackageCost)}</div>
                      <Link
                        to={`/providers/${member.providerId}`}
                        className="av-btn av-btn-outline av-btn-press btn-sm"
                      >
                        View &amp; request
                      </Link>
                    </div>
                  </div>
                );
              })}
            </div>
          ) : (
            <p className="text-muted small mb-0">
              No providers matched the selected categories within this radius. Try widening the radius or adjusting the budget.
            </p>
          )}
          </div>
        </div>
      )}
    </div>
  );
}
