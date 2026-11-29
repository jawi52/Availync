import { useEffect, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { ErrorBanner } from '../components/StateBanner.jsx';
import LocationSelector from '../components/LocationSelector.jsx';
import {
  findAreaCoordinates,
  inferCityAndAreaFromProfile,
  resolveBackendAreaId,
} from '../data/pakistanLocations.js';
import { useAuth } from '../context/AuthContext.jsx';
import { availabilityApi } from '../services/availabilityApi.js';
import { catalogueApi } from '../services/catalogueApi.js';
import { providersApi } from '../services/providersApi.js';
import { formatPkr } from '../utils/formatters.js';

const STEPS = [
  { num: 1, label: 'Location' },
  { num: 2, label: 'Skills' },
  { num: 3, label: 'Time and budget' },
];

export default function ProviderOnboardingPage() {
  const { isAuthenticated, refreshUser } = useAuth();
  const navigate = useNavigate();

  const [step, setStep] = useState(1);
  const [areas, setAreas] = useState([]);
  const [categories, setCategories] = useState([]);
  const [skills, setSkills] = useState([]);

  // Step 1: Location & Profile
  const [locationMode, setLocationMode] = useState('area'); // 'area' | 'coords'
  const [selectedCity, setSelectedCity] = useState('');
  const [selectedArea, setSelectedArea] = useState('');
  const [latitude, setLatitude] = useState('');
  const [longitude, setLongitude] = useState('');
  const [addressText, setAddressText] = useState('');
  const [serviceRadiusKm, setServiceRadiusKm] = useState('10');
  const [claimedExperienceYears, setClaimedExperienceYears] = useState('2');
  const [bio, setBio] = useState('');

  // Step 2: Category & Skills
  const [categoryId, setCategoryId] = useState('');
  const [selectedSkillIds, setSelectedSkillIds] = useState([]);

  // Step 3: Time & Budget
  const [preferredDays, setPreferredDays] = useState([1, 2, 3, 4, 5]); // Mon-Fri
  const [startTime, setStartTime] = useState('09:00');
  const [endTime, setEndTime] = useState('18:00');
  const [basePrice, setBasePrice] = useState('2500');
  const [listingDescription, setListingDescription] = useState('');

  const [validationError, setValidationError] = useState(null);
  const [submitting, setSubmitting] = useState(false);
  const [submitResult, setSubmitResult] = useState(null);

  useEffect(() => {
    Promise.all([catalogueApi.getAreas(), catalogueApi.getCategories()])
      .then(([areaList, catList]) => {
        const aArr = Array.isArray(areaList) ? areaList : [];
        const cArr = Array.isArray(catList) ? catList : [];
        setAreas(aArr);
        setCategories(cArr);
      })
      .catch(() => {});
  }, []);

  useEffect(() => {
    if (!isAuthenticated) return;
    providersApi
      .getMyProfile()
      .then((prof) => {
        if (!prof) return;
        const inferred = inferCityAndAreaFromProfile(prof, areas);
        if (inferred.city && inferred.area) {
          setLocationMode('area');
          setSelectedCity(inferred.city);
          setSelectedArea(inferred.area);
        } else if (prof.latitude != null && prof.longitude != null) {
          setLocationMode('coords');
          setLatitude(String(prof.latitude));
          setLongitude(String(prof.longitude));
        }
        if (prof.addressText) setAddressText(prof.addressText);
        if (prof.serviceRadiusKm) setServiceRadiusKm(String(prof.serviceRadiusKm));
        if (prof.claimedExperienceYears != null) setClaimedExperienceYears(String(prof.claimedExperienceYears));
        if (prof.bio) setBio(prof.bio);
      })
      .catch(() => {});
  }, [isAuthenticated, areas]);

  useEffect(() => {
    if (!categoryId) {
      return;
    }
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
      () => setValidationError('Could not retrieve GPS coordinates. Please select an area or enter coordinates.')
    );
  };

  const validateStep = (targetStep) => {
    setValidationError(null);
    if (targetStep === 1) {
      if (locationMode === 'area' && (!selectedCity || !selectedArea)) {
        setValidationError('Please select your city and service area.');
        return false;
      }
      if (locationMode === 'coords' && (!latitude || !longitude)) {
        setValidationError('Please provide both latitude and longitude or use your GPS location.');
        return false;
      }
      const rad = Number(serviceRadiusKm);
      if (!rad || rad <= 0 || rad > 200) {
        setValidationError('Service radius must be between 1 and 200 km.');
        return false;
      }
    }
    if (targetStep === 2) {
      if (!categoryId) {
        setValidationError('Please select a service category.');
        return false;
      }
      if (selectedSkillIds.length === 0) {
        setValidationError('Please select at least one skill.');
        return false;
      }
    }
    if (targetStep === 3) {
      if (basePrice && Number(basePrice) < 0) {
        setValidationError('Budget / base price cannot be negative.');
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

  const handleSubmit = async (e) => {
    e.preventDefault();
    if (!validateStep(3)) return;
    if (!isAuthenticated) {
      navigate('/login');
      return;
    }

    setSubmitting(true);
    setValidationError(null);

    try {
      const backendAreaId =
        locationMode === 'area' ? resolveBackendAreaId(selectedCity, selectedArea, areas) : null;
      const areaCoords =
        locationMode === 'area' ? findAreaCoordinates(selectedCity, selectedArea) : null;

      const profilePayload = {
        bio: bio.trim() || null,
        claimedExperienceYears: Number(claimedExperienceYears) || 0,
        areaId: backendAreaId,
        addressText: addressText.trim() || (areaCoords ? areaCoords.label : null),
        latitude:
          locationMode === 'coords'
            ? Number(latitude)
            : backendAreaId
              ? null
              : areaCoords?.latitude ?? null,
        longitude:
          locationMode === 'coords'
            ? Number(longitude)
            : backendAreaId
              ? null
              : areaCoords?.longitude ?? null,
        serviceRadiusKm: Number(serviceRadiusKm) || 10,
      };

      const profRes = await providersApi.saveMyProfile(profilePayload);

      // Create service listing if category & skills chosen
      if (categoryId && selectedSkillIds.length > 0) {
        await providersApi
          .createListing({
            categoryId: Number(categoryId),
            skillIds: selectedSkillIds,
            basePrice: basePrice ? Number(basePrice) : null,
            pricingType: basePrice ? 'Fixed' : 'Quote',
            description: listingDescription.trim() || null,
          })
          .catch(() => {
            // Ignore conflict if listing for this category already exists
          });
      }

      // Save weekly availability if days selected
      if (preferredDays.length > 0 && startTime && endTime) {
        const [sh, sm] = startTime.split(':').map(Number);
        const [eh, em] = endTime.split(':').map(Number);
        const startMin = sh * 60 + sm;
        const endMin = eh * 60 + em;
        if (endMin > startMin) {
          const rules = preferredDays.map((dayOfWeek) => ({
            dayOfWeek,
            startMinute: startMin,
            endMinute: endMin,
          }));
          await availabilityApi.saveRules(rules).catch(() => {});
        }
      }

      await refreshUser();
      setSubmitResult(profRes);
    } catch (err) {
      setValidationError(err);
    } finally {
      setSubmitting(false);
    }
  };

  const selectedAreaName =
    locationMode === 'coords'
      ? latitude && longitude
        ? `GPS (${latitude}, ${longitude})`
        : 'Custom location'
      : selectedArea && selectedCity
        ? `${selectedArea}, ${selectedCity}`
        : selectedCity || 'Not selected';

  const selectedCategoryName =
    categories.find((c) => String(c.id) === String(categoryId))?.name || 'Provider onboarding';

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
        {submitResult ? (
          <div className="av-card-lg p-4 p-md-5 mx-auto text-center" style={{ maxWidth: 560 }}>
            <div className="av-tag av-tag-success mb-3">Profile saved</div>
            <h1 className="h3 fw-bold mb-2">Your provider profile is ready</h1>
            <p className="text-muted mb-4">
              Status: <strong>{submitResult.profileStatus || 'Saved'}</strong>. You can now manage your
              availability, listings, and incoming requests from your Provider Dashboard.
            </p>
            <div className="d-flex justify-content-center gap-3">
              <Link to="/provider/dashboard" className="av-btn av-btn-aubergine av-btn-press">
                Open Provider Dashboard
              </Link>
              <Link to="/provider/availability" className="av-btn av-btn-outline av-btn-press">
                Manage availability
              </Link>
            </div>
          </div>
        ) : (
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
                      <label htmlFor="onb-address" className="form-label small fw-semibold">
                        City, street, or landmark (optional)
                      </label>
                      <input
                        id="onb-address"
                        type="text"
                        className="av-input av-input-pill"
                        placeholder="e.g. F-10 Markaz, Islamabad or Clifton Block 5, Karachi"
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

                    <div className="row g-3 mt-1">
                      <div className="col-md-6">
                        <label htmlFor="onb-radius" className="form-label small fw-semibold">
                          Service radius (km)
                        </label>
                        <input
                          id="onb-radius"
                          type="number"
                          min="1"
                          max="200"
                          className="av-input av-input-pill"
                          value={serviceRadiusKm}
                          onChange={(e) => setServiceRadiusKm(e.target.value)}
                        />
                      </div>
                      <div className="col-md-6">
                        <label htmlFor="onb-exp" className="form-label small fw-semibold">
                          Years of experience
                        </label>
                        <input
                          id="onb-exp"
                          type="number"
                          min="0"
                          max="80"
                          className="av-input av-input-pill"
                          value={claimedExperienceYears}
                          onChange={(e) => setClaimedExperienceYears(e.target.value)}
                        />
                      </div>
                    </div>

                    <div>
                      <label htmlFor="onb-bio" className="form-label small fw-semibold">
                        Short bio (optional)
                      </label>
                      <textarea
                        id="onb-bio"
                        rows={2}
                        className="av-textarea"
                        placeholder="Describe your experience and the areas you serve..."
                        value={bio}
                        onChange={(e) => setBio(e.target.value)}
                      />
                    </div>
                  </div>
                )}

                {step === 2 && (
                  <div className="d-flex flex-column gap-3">
                    <h2 className="h5 fw-bold mb-1">2. Which skills do you offer?*</h2>

                    <div>
                      <label htmlFor="onb-cat" className="form-label small fw-semibold">
                        Service category
                      </label>
                      <select
                        id="onb-cat"
                        className="av-select av-input-pill"
                        value={categoryId}
                        onChange={(e) => {
                          setCategoryId(e.target.value);
                          setSelectedSkillIds([]);
                        }}
                      >
                        <option value="">Select your service category</option>
                        {categories.map((c) => (
                          <option key={c.id} value={c.id}>
                            {c.name}
                          </option>
                        ))}
                      </select>
                    </div>

                    <p className="small text-muted mb-1">
                      Showing skills for {selectedCategoryName} only.
                    </p>

                    <div className="d-flex flex-wrap gap-2">
                      {skills.map((sk) => {
                        const checked = selectedSkillIds.includes(sk.id);
                        return (
                          <label
                            key={sk.id}
                            className={`d-inline-flex align-items-center gap-2 px-3 py-2 rounded-pill border ${
                              checked ? 'border-dark bg-light fw-semibold' : 'bg-white'
                            }`}
                            style={{ cursor: 'pointer', borderColor: 'var(--av-border)' }}
                          >
                            <input
                              type="checkbox"
                              className="form-check-input mt-0"
                              checked={checked}
                              onChange={() =>
                                setSelectedSkillIds((prev) =>
                                  prev.includes(sk.id)
                                    ? prev.filter((id) => id !== sk.id)
                                    : [...prev, sk.id]
                                )
                              }
                            />
                            <span className="small">{sk.name}</span>
                          </label>
                        );
                      })}
                    </div>
                  </div>
                )}

                {step === 3 && (
                  <div className="d-flex flex-column gap-3">
                    <h2 className="h5 fw-bold mb-1">3. Availability and base rate</h2>

                    <div className="row g-3">
                      <div className="col-md-6">
                        <label htmlFor="onb-start" className="form-label small fw-semibold">
                          Daily start time (Pakistan time)
                        </label>
                        <input
                          id="onb-start"
                          type="time"
                          className="av-input av-input-pill"
                          value={startTime}
                          onChange={(e) => setStartTime(e.target.value)}
                        />
                      </div>
                      <div className="col-md-6">
                        <label htmlFor="onb-end" className="form-label small fw-semibold">
                          Daily end time (Pakistan time)
                        </label>
                        <input
                          id="onb-end"
                          type="time"
                          className="av-input av-input-pill"
                          value={endTime}
                          onChange={(e) => setEndTime(e.target.value)}
                        />
                      </div>
                    </div>

                    <div>
                      <div className="form-label small fw-semibold">Working days</div>
                      <div className="d-flex flex-wrap gap-2">
                        {[
                          { d: 1, l: 'Mon' },
                          { d: 2, l: 'Tue' },
                          { d: 3, l: 'Wed' },
                          { d: 4, l: 'Thu' },
                          { d: 5, l: 'Fri' },
                          { d: 6, l: 'Sat' },
                          { d: 0, l: 'Sun' },
                        ].map((item) => {
                          const active = preferredDays.includes(item.d);
                          return (
                            <button
                              key={item.d}
                              type="button"
                              onClick={() =>
                                setPreferredDays((prev) =>
                                  prev.includes(item.d)
                                    ? prev.filter((x) => x !== item.d)
                                    : [...prev, item.d]
                                )
                              }
                              className={`av-btn btn-sm px-3 ${
                                active ? 'av-btn-aubergine' : 'av-btn-outline'
                              }`}
                            >
                              {item.l}
                            </button>
                          );
                        })}
                      </div>
                    </div>

                    <div>
                      <label htmlFor="onb-price" className="form-label small fw-semibold">
                        Starting price (PKR)
                      </label>
                      <input
                        id="onb-price"
                        type="number"
                        min="0"
                        className="av-input av-input-pill"
                        placeholder="e.g. 2500"
                        value={basePrice}
                        onChange={(e) => setBasePrice(e.target.value)}
                      />
                    </div>

                    <div>
                      <label htmlFor="onb-list-desc" className="form-label small fw-semibold">
                        Service description (optional)
                      </label>
                      <input
                        id="onb-list-desc"
                        type="text"
                        className="av-input av-input-pill"
                        placeholder="What is included in your starting price?"
                        value={listingDescription}
                        onChange={(e) => setListingDescription(e.target.value)}
                      />
                    </div>
                  </div>
                )}

                <ErrorBanner error={validationError} />

                <div className="d-flex align-items-center gap-3 mt-4 pt-2">
                  {step > 1 && (
                    <button
                      type="button"
                      onClick={() => setStep((s) => s - 1)}
                      className="av-btn av-btn-ghost av-btn-press"
                    >
                      Back
                    </button>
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
                      disabled={submitting}
                      className="av-btn av-btn-aubergine av-btn-press px-4"
                    >
                      {isAuthenticated
                        ? submitting
                          ? 'Saving profile...'
                          : 'Save provider profile'
                        : 'Log in to save profile'}
                    </button>
                  )}
                </div>
              </form>
            </div>

            {/* Live Synced Side Preview Card matching PDF Pages 6-8 */}
            <div className="col-lg-4">
              <div className="av-card-lg overflow-hidden position-sticky" style={{ top: 24 }}>
                <div
                  className="av-card-gradient p-4 d-flex align-items-end"
                  style={{ minHeight: 150, borderRadius: 0 }}
                >
                  <div className="fw-bold small" style={{ color: 'rgba(255,255,255,0.9)' }}>
                    {selectedCategoryName} &middot; Live preview
                  </div>
                </div>

                <div className="p-4">
                  <div className="fw-bold mb-3">Details for your profile</div>

                  <div className="d-flex flex-column gap-3 small">
                    <div>
                      <div className="fw-bold text-dark">
                        {selectedAreaName}
                        {addressText ? ` · ${addressText}` : ''}
                      </div>
                      <div className="text-muted">Location (up to {serviceRadiusKm || 10} km)</div>
                    </div>

                    <div>
                      <div className="fw-bold text-dark">
                        {selectedSkillNames.length > 0
                          ? selectedSkillNames.join(', ')
                          : 'Select skills in step 2'}
                      </div>
                      <div className="text-muted">Skills</div>
                    </div>

                    <div>
                      <div className="fw-bold text-dark">
                        {preferredDays.length} days/week &middot; {startTime} – {endTime} PKT
                      </div>
                      <div className="text-muted">Date and time</div>
                    </div>

                    <div>
                      <div className="fw-bold text-dark">
                        {basePrice ? formatPkr(basePrice) : 'Quote required'}
                      </div>
                      <div className="text-muted">Starting budget</div>
                    </div>
                  </div>
                </div>
              </div>
            </div>
          </div>
        )}
      </main>
    </div>
  );
}
