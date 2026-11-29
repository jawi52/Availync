import { useEffect, useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import LocationSelector from '../components/LocationSelector.jsx';
import { ErrorBanner } from '../components/StateBanner.jsx';
import { findAreaCoordinates } from '../data/pakistanLocations.js';
import { catalogueApi } from '../services/catalogueApi.js';
import { formatPkr } from '../utils/formatters.js';

const STEPS = [
  { num: 1, label: 'Location' },
  { num: 2, label: 'Skills' },
  { num: 3, label: 'Time and budget' },
];

export default function CustomerOnboardingPage() {
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();

  const [step, setStep] = useState(1);
  const [categories, setCategories] = useState([]);
  const [skills, setSkills] = useState([]);

  // Step 1: Location
  const [locationMode, setLocationMode] = useState('area');
  const [selectedCity, setSelectedCity] = useState('');
  const [selectedArea, setSelectedArea] = useState('');
  const [latitude, setLatitude] = useState('');
  const [longitude, setLongitude] = useState('');
  const [addressText, setAddressText] = useState('');

  // Step 2: Category & Skills (explicit selection, never defaulted)
  const [categoryId, setCategoryId] = useState(() => Number(searchParams.get('categoryId')) || '');
  const [selectedSkillIds, setSelectedSkillIds] = useState([]);

  // Step 3: Time, Budget & Preferences
  const [whenDate, setWhenDate] = useState('');
  const [whenTime, setWhenTime] = useState('');
  const [budget, setBudget] = useState('');
  const [radiusKm, setRadiusKm] = useState('10');
  const [minRating, setMinRating] = useState('');

  const [validationError, setValidationError] = useState(null);

  useEffect(() => {
    catalogueApi
      .getCategories()
      .then((catList) => setCategories(Array.isArray(catList) ? catList : []))
      .catch(() => setCategories([]));
  }, []);

  useEffect(() => {
    if (!categoryId) return;
    catalogueApi
      .getCategorySkills(categoryId)
      .then((data) => setSkills(Array.isArray(data) ? data : []))
      .catch(() => setSkills([]));
  }, [categoryId]);

  const handleUseLocation = () => {
    if (!navigator.geolocation) {
      setValidationError('Geolocation is not supported in this browser.');
      return;
    }
    navigator.geolocation.getCurrentPosition(
      (pos) => {
        setLocationMode('coords');
        setLatitude(pos.coords.latitude.toFixed(6));
        setLongitude(pos.coords.longitude.toFixed(6));
        setValidationError(null);
      },
      () => setValidationError('Could not retrieve GPS coordinates. Please select your city and area.')
    );
  };

  const validateStep = (targetStep) => {
    setValidationError(null);
    if (targetStep === 1) {
      if (locationMode === 'area' && (!selectedCity || !selectedArea)) {
        setValidationError('Please select your city and area.');
        return false;
      }
      if (locationMode === 'coords' && (!latitude || !longitude)) {
        setValidationError('Please provide GPS coordinates or select your city and area.');
        return false;
      }
    }
    if (targetStep === 2) {
      if (!categoryId) {
        setValidationError('Please select a service category.');
        return false;
      }
    }
    if (targetStep === 3) {
      if (budget && Number(budget) < 0) {
        setValidationError('Budget cannot be negative.');
        return false;
      }
    }
    return true;
  };

  const handleNext = () => {
    if (validateStep(step)) {
      setStep((s) => Math.min(3, s + 1));
    }
  };

  const handleSubmit = (e) => {
    e.preventDefault();
    if (!validateStep(3)) return;

    const params = new URLSearchParams();
    params.set('categoryId', String(categoryId));
    if (selectedSkillIds.length > 0) params.set('skills', selectedSkillIds.join(','));

    if (locationMode === 'area') {
      params.set('city', selectedCity);
      params.set('area', selectedArea);
    } else if (latitude && longitude) {
      params.set('lat', String(latitude));
      params.set('lng', String(longitude));
      params.set('locLabel', addressText.trim() || 'Your current location');
    }

    if (budget) params.set('budget', String(budget));
    if (minRating) params.set('minRating', String(minRating));
    if (radiusKm) params.set('radiusKm', String(radiusKm));
    if (whenDate) params.set('date', whenDate);
    if (whenTime) params.set('time', whenTime);

    navigate(`/search?${params.toString()}`);
  };

  const areaCoords =
    locationMode === 'area' ? findAreaCoordinates(selectedCity, selectedArea) : null;
  const selectedLocationLabel =
    locationMode === 'coords'
      ? latitude && longitude
        ? `GPS (${latitude}, ${longitude})`
        : 'Custom location'
      : areaCoords
        ? areaCoords.label
        : selectedCity || 'Not selected';

  const selectedCategoryName =
    categories.find((c) => String(c.id) === String(categoryId))?.name || 'Find a service';

  const selectedSkillNames = skills
    .filter((s) => selectedSkillIds.includes(s.id))
    .map((s) => s.name);

  return (
    <div className="min-vh-100 d-flex flex-column" style={{ backgroundColor: 'var(--av-cream)' }}>
      {/* Top Stepper Header matching PDF Pages 6-8 */}
      <header className="bg-white border-bottom py-3" style={{ borderColor: 'var(--av-border)' }}>
        <div className="container d-flex align-items-center justify-content-between gap-3">
          <div className="d-flex align-items-center gap-4">
            <Link to="/" className="av-brand-wordmark">
              Availync
            </Link>

            <div className="d-flex flex-column">
              <div className="d-flex align-items-center">
                {STEPS.map((s, idx) => (
                  <div key={s.num} className="d-flex align-items-center">
                    <button
                      type="button"
                      onClick={() => {
                        if (s.num < step) setStep(s.num);
                      }}
                      className={`av-stepper-dot p-0 ${
                        step === s.num ? 'is-active' : step > s.num ? 'is-done' : ''
                      }`}
                      style={{ cursor: s.num < step ? 'pointer' : 'default' }}
                      aria-label={`Step ${s.num}: ${s.label}`}
                    />
                    {idx < STEPS.length - 1 && (
                      <div className={`av-stepper-line ${step > s.num ? 'is-done' : ''}`} />
                    )}
                  </div>
                ))}
              </div>
              <div className="small fw-semibold mt-1" style={{ color: 'var(--av-dark)' }}>
                {step}: {STEPS[step - 1].label}
              </div>
            </div>
          </div>

          <Link to="/" className="small fw-semibold text-muted">
            Exit
          </Link>
        </div>
      </header>

      <main className="container py-4 py-md-5 flex-grow-1">
        <div className="row g-4 align-items-start">
          {/* Main Left Form Card */}
          <div className="col-lg-8">
            <form onSubmit={handleSubmit} className="av-card-lg p-4 p-md-5 av-step-enter" key={step}>
              <h1 className="av-serif-heading h2 mb-3">{selectedCategoryName}</h1>

              {step === 1 && (
                <div className="d-flex flex-column gap-3">
                  <h2 className="h5 fw-bold mb-1">1. Your location*</h2>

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

                  <div>
                    <label htmlFor="cust-address" className="form-label small fw-semibold">
                      Street or landmark (optional)
                    </label>
                    <input
                      id="cust-address"
                      type="text"
                      className="av-input av-input-pill"
                      placeholder="e.g. Street 4, Phase 2"
                      value={addressText}
                      onChange={(e) => setAddressText(e.target.value)}
                    />
                  </div>

                  <div className="d-flex flex-wrap align-items-center gap-2">
                    <button
                      type="button"
                      onClick={handleUseLocation}
                      className="av-btn av-btn-outline av-btn-press btn-sm px-3"
                    >
                      Use my location
                    </button>
                    {locationMode === 'coords' && (
                      <span className="small text-muted">
                        Coordinates: {latitude}, {longitude}
                      </span>
                    )}
                  </div>
                </div>
              )}

              {step === 2 && (
                <div className="d-flex flex-column gap-3">
                  <h2 className="h5 fw-bold mb-1">2. Which skills do you need?*</h2>

                  <div>
                    <label htmlFor="cust-cat" className="form-label small fw-semibold">
                      Service category
                    </label>
                    <select
                      id="cust-cat"
                      className="av-select av-input-pill"
                      value={categoryId}
                      onChange={(e) => {
                        const val = e.target.value;
                        setCategoryId(val);
                        setSelectedSkillIds([]);
                        if (!val) setSkills([]);
                      }}
                    >
                      <option value="">Select a service category</option>
                      {categories.map((c) => (
                        <option key={c.id} value={c.id}>
                          {c.name}
                        </option>
                      ))}
                    </select>
                  </div>

                  {categoryId && (
                    <div>
                      <div className="small text-muted mb-2">
                        Showing skills for {selectedCategoryName} only (optional).
                      </div>
                      <div className="d-flex flex-wrap gap-2">
                        {skills.map((skill) => {
                          const checked = selectedSkillIds.includes(skill.id);
                          return (
                            <label
                              key={skill.id}
                              className={`av-tag border px-3 py-2 ${
                                checked ? 'av-tag-aubergine' : 'bg-white text-dark'
                              }`}
                              style={{ cursor: 'pointer' }}
                            >
                              <input
                                type="checkbox"
                                className="form-check-input me-2 mt-0"
                                checked={checked}
                                onChange={() =>
                                  setSelectedSkillIds((prev) =>
                                    prev.includes(skill.id)
                                      ? prev.filter((id) => id !== skill.id)
                                      : [...prev, skill.id]
                                  )
                                }
                              />
                              {skill.name}
                            </label>
                          );
                        })}
                      </div>
                    </div>
                  )}
                </div>
              )}

              {step === 3 && (
                <div className="d-flex flex-column gap-3">
                  <h2 className="h5 fw-bold mb-1">3. When do you need it?</h2>

                  <div className="row g-3">
                    <div className="col-md-6">
                      <label htmlFor="cust-date" className="form-label small fw-semibold">
                        Date
                      </label>
                      <input
                        id="cust-date"
                        type="date"
                        className="av-input av-input-pill"
                        value={whenDate}
                        onChange={(e) => setWhenDate(e.target.value)}
                      />
                    </div>
                    <div className="col-md-6">
                      <label htmlFor="cust-time" className="form-label small fw-semibold">
                        Time (Pakistan time)
                      </label>
                      <input
                        id="cust-time"
                        type="time"
                        className="av-input av-input-pill"
                        value={whenTime}
                        onChange={(e) => setWhenTime(e.target.value)}
                      />
                    </div>
                  </div>

                  <h3 className="h6 fw-bold mt-2 mb-0">Budget and preferences</h3>
                  <div className="row g-3">
                    <div className="col-md-4">
                      <label htmlFor="cust-budget" className="form-label small fw-semibold">
                        Budget (PKR)
                      </label>
                      <input
                        id="cust-budget"
                        type="number"
                        min="0"
                        step="500"
                        placeholder="e.g. 3000"
                        className="av-input av-input-pill"
                        value={budget}
                        onChange={(e) => setBudget(e.target.value)}
                      />
                    </div>
                    <div className="col-md-4">
                      <label htmlFor="cust-radius" className="form-label small fw-semibold">
                        Radius
                      </label>
                      <select
                        id="cust-radius"
                        className="av-select av-input-pill"
                        value={radiusKm}
                        onChange={(e) => setRadiusKm(e.target.value)}
                      >
                        <option value="5">Up to 5 km</option>
                        <option value="10">Up to 10 km</option>
                        <option value="20">Up to 20 km</option>
                        <option value="50">Up to 50 km</option>
                      </select>
                    </div>
                    <div className="col-md-4">
                      <label htmlFor="cust-rating" className="form-label small fw-semibold">
                        Minimum rating
                      </label>
                      <select
                        id="cust-rating"
                        className="av-select av-input-pill"
                        value={minRating}
                        onChange={(e) => setMinRating(e.target.value)}
                      >
                        <option value="">Any rating</option>
                        <option value="3.5">3.5+ stars</option>
                        <option value="4">4.0+ stars</option>
                        <option value="4.5">4.5+ stars</option>
                      </select>
                    </div>
                  </div>
                </div>
              )}

              <ErrorBanner error={validationError} className="mt-3" />

              <div className="d-flex align-items-center justify-content-between mt-4 pt-2">
                {step > 1 ? (
                  <button
                    type="button"
                    onClick={() => setStep((s) => s - 1)}
                    className="av-btn av-btn-ghost"
                  >
                    Back
                  </button>
                ) : (
                  <span />
                )}

                {step < 3 ? (
                  <button
                    type="button"
                    onClick={handleNext}
                    className="av-btn av-btn-aubergine av-btn-press px-4"
                  >
                    Next
                  </button>
                ) : (
                  <button
                    type="submit"
                    className="av-btn av-btn-aubergine av-btn-press px-4"
                  >
                    Find providers
                  </button>
                )}
              </div>
            </form>
          </div>

          {/* Right Summary Card matching PDF Pages 6-8 */}
          <div className="col-lg-4">
            <div className="av-card overflow-hidden">
              <div
                className="av-card-gradient p-4 d-flex align-items-end"
                style={{ minHeight: 130, borderRadius: 0 }}
              >
                <div className="small fw-semibold">Your request summary</div>
              </div>
              <div className="p-4">
                <h2 className="h6 fw-bold mb-3">Details for your provider</h2>
                <div className="d-flex flex-column gap-3 small">
                  <div>
                    <div className="fw-semibold text-dark">{selectedLocationLabel}</div>
                    <div className="text-muted">Location</div>
                  </div>
                  <div>
                    <div className="fw-semibold text-dark">
                      {categoryId
                        ? selectedSkillNames.length > 0
                          ? `${selectedCategoryName} (${selectedSkillNames.join(', ')})`
                          : selectedCategoryName
                        : 'Not selected'}
                    </div>
                    <div className="text-muted">Skills</div>
                  </div>
                  <div>
                    <div className="fw-semibold text-dark">
                      {whenDate ? `${whenDate}${whenTime ? ` at ${whenTime}` : ''}` : 'Flexible'}
                    </div>
                    <div className="text-muted">Date and time</div>
                  </div>
                  <div>
                    <div className="fw-semibold text-dark">
                      {budget ? formatPkr(Number(budget)) : 'Any budget'}
                    </div>
                    <div className="text-muted">Budget</div>
                  </div>
                </div>
              </div>
            </div>
          </div>
        </div>
      </main>
    </div>
  );
}
