import { useEffect, useRef, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import BrandLogo from '../components/BrandLogo.jsx';
import { ErrorBanner } from '../components/StateBanner.jsx';
import LocationSelector from '../components/LocationSelector.jsx';
import {
  findAreaCoordinates,
  findNearestCityArea,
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
  const { isAuthenticated, refreshUser, setActiveMode } = useAuth();
  const navigate = useNavigate();

  const [step, setStep] = useState(1);
  const [areas, setAreas] = useState([]);
  const [categories, setCategories] = useState([]);
  const [skills, setSkills] = useState([]);

  const [locationMode, setLocationMode] = useState('area');
  const [selectedCity, setSelectedCity] = useState('');
  const [selectedArea, setSelectedArea] = useState('');
  const [selectedAreaCoords, setSelectedAreaCoords] = useState(null);
  const [latitude, setLatitude] = useState('');
  const [longitude, setLongitude] = useState('');
  const [addressText, setAddressText] = useState('');
  const [serviceRadiusKm, setServiceRadiusKm] = useState('10');
  const [claimedExperienceYears, setClaimedExperienceYears] = useState('2');
  const [bio, setBio] = useState('');

  const [categoryId, setCategoryId] = useState('');
  const [selectedSkillIds, setSelectedSkillIds] = useState([]);

  const [preferredDays, setPreferredDays] = useState([1, 2, 3, 4, 5]);
  const [startTime, setStartTime] = useState('09:00');
  const [endTime, setEndTime] = useState('18:00');
  const [listingTitle, setListingTitle] = useState('');
  const [priceModel, setPriceModel] = useState('Fixed');
  const [basePrice, setBasePrice] = useState('2500');
  const [listingDescription, setListingDescription] = useState('');

  const [skillsLoading, setSkillsLoading] = useState(false);
  const [skillsError, setSkillsError] = useState(null);
  const [refDataLoaded, setRefDataLoaded] = useState(false);
  const [loadError, setLoadError] = useState(null);
  const [validationError, setValidationError] = useState(null);
  const [submitting, setSubmitting] = useState(false);
  const [submitResult, setSubmitResult] = useState(null);

  const skillRequestRef = useRef(0);
  const hydratedRef = useRef(false);
  const profileHydratedRef = useRef(false);

  const loadReferenceData = () => {
    setLoadError(null);
    Promise.all([catalogueApi.getAreas(), catalogueApi.getCategories()])
      .then(([areaList, catList]) => {
        const aArr = Array.isArray(areaList) ? areaList : [];
        const cArr = Array.isArray(catList) ? catList : [];
        setAreas(aArr);
        setCategories(cArr);
      })
      .catch((err) => {
        setLoadError(err);
      })
      .finally(() => {
        setRefDataLoaded(true);
      });
  };

  useEffect(() => {
    const id = setTimeout(() => {
      loadReferenceData();
    }, 0);
    return () => clearTimeout(id);
  }, []);

  useEffect(() => {
    if (!isAuthenticated || profileHydratedRef.current) return;
    if (!refDataLoaded) return;
    profileHydratedRef.current = true;
    providersApi
      .getMyProfile()
      .then((prof) => {
        if (!prof) return null;
        const inferred = inferCityAndAreaFromProfile(prof, areas);
        if (inferred.city && inferred.area) {
          setLocationMode('area');
          setSelectedCity(inferred.city);
          setSelectedArea(inferred.area);
          const inferredCoords = findAreaCoordinates(inferred.city, inferred.area);
          if (inferredCoords) setSelectedAreaCoords(inferredCoords);
        } else if (prof.latitude != null && prof.longitude != null) {
          setLocationMode('coords');
          setLatitude(String(prof.latitude));
          setLongitude(String(prof.longitude));
        }
        if (prof.addressText) setAddressText(prof.addressText);
        if (prof.serviceRadiusKm) setServiceRadiusKm(String(prof.serviceRadiusKm));
        if (prof.claimedExperienceYears != null) setClaimedExperienceYears(String(prof.claimedExperienceYears));
        if (prof.bio) setBio(prof.bio);
        return prof;
      })
      .then((prof) => {
        if (!prof || prof.profileStatus === 'Suspended' || hydratedRef.current) return;
        hydratedRef.current = true;
        return providersApi
          .getMyListings()
          .then((listings) => {
            if (!Array.isArray(listings) || listings.length === 0) return;
            const listing = listings[0];
            if (listing.categoryId) {
              const savedCategoryId = String(listing.categoryId);
              setSkills([]);
              setSkillsError(null);
              setSkillsLoading(true);
              setCategoryId(savedCategoryId);
              if (Array.isArray(listing.skills)) {
                const savedSkillIds = listing.skills.map((skill) => Number(skill.id)).filter((id) => id > 0);
                catalogueApi
                  .getCategorySkills(savedCategoryId)
                  .then((categorySkills) => {
                    const validIds = new Set((Array.isArray(categorySkills) ? categorySkills : []).map((skill) => skill.id));
                    setSelectedSkillIds(savedSkillIds.filter((id) => validIds.has(id)));
                  })
                  .catch(() => setSelectedSkillIds([]));
              }
            }
            if (listing.title) setListingTitle(listing.title);
            if (listing.description) setListingDescription(listing.description);
            if (listing.priceModel) setPriceModel(listing.priceModel);
            if (listing.priceAmount != null) setBasePrice(String(listing.priceAmount));
          })
          .catch((err) => {
            if (err?.status !== 404 && err?.status !== 403) setLoadError(err);
          });
      })
      .catch((err) => {
        if (err?.status !== 404 && err?.status !== 403) {
          setLoadError(err);
        }
      });
  }, [isAuthenticated, refDataLoaded, areas]);

  useEffect(() => {
    const requestId = ++skillRequestRef.current;

    if (!categoryId) {
      return;
    }

    catalogueApi
      .getCategorySkills(categoryId)
      .then((data) => {
        if (skillRequestRef.current !== requestId) return;
        setSkills(Array.isArray(data) ? data : []);
      })
      .catch((err) => {
        if (skillRequestRef.current !== requestId) return;
        setSkills([]);
        setSkillsError(err);
      })
      .finally(() => {
        if (skillRequestRef.current === requestId) setSkillsLoading(false);
      });

    return () => {
      if (skillRequestRef.current === requestId) skillRequestRef.current += 1;
    };
  }, [categoryId]);

  const handleUseLocation = () => {
    if (!navigator.geolocation) {
      setValidationError('Geolocation is not supported in this browser.');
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
      const validSkillIds = new Set(skills.map((skill) => skill.id));
      const invalidSelection = selectedSkillIds.some((id) => !validSkillIds.has(id));
      if (skillsLoading) {
        setValidationError('Please wait until the category skills finish loading.');
        return false;
      }
      if (invalidSelection) {
        setValidationError('Your skill selection changed categories. Please choose skills again.');
        setSelectedSkillIds([]);
        return false;
      }
      if (selectedSkillIds.length === 0) {
        setValidationError('Please select at least one skill.');
        return false;
      }
    }
    if (targetStep === 3) {
      if (preferredDays.length === 0) {
        setValidationError('Please select at least one working day.');
        return false;
      }
      if (!startTime || !endTime || endTime <= startTime) {
        setValidationError('Daily end time must be after start time.');
        return false;
      }
      const effectiveTitle = (listingTitle || `${selectedCategoryName} Service`).trim();
      if (!effectiveTitle || effectiveTitle.length > 150) {
        setValidationError('Please provide a listing title (1–150 characters).');
        return false;
      }
      if (priceModel !== 'Quote') {
        const numericPrice = Number(basePrice);
        if (basePrice === '' || Number.isNaN(numericPrice) || numericPrice < 0) {
          setValidationError('Please enter a valid non-negative price for your selected pricing model.');
          return false;
        }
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
    if (!validateStep(1) || !validateStep(2) || !validateStep(3)) return;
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
        locationMode === 'area'
          ? (selectedAreaCoords && selectedAreaCoords.latitude != null && selectedAreaCoords.longitude != null
              ? selectedAreaCoords
              : findAreaCoordinates(selectedCity, selectedArea))
          : null;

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

      const resolvedCategoryId = Number(categoryId);
      const effectiveTitle = (listingTitle.trim() || `${selectedCategoryName} Service`).slice(0, 150);
      const listingPayload = {
        categoryId: resolvedCategoryId,
        title: effectiveTitle,
        description: listingDescription.trim() || null,
        priceModel,
        priceAmount: priceModel === 'Quote' ? null : Number(basePrice),
        isActive: true,
        skillIds: selectedSkillIds,
      };

      const existingListings = await providersApi.getMyListings();
      const matchingListing = Array.isArray(existingListings)
        ? existingListings.find((l) => Number(l.categoryId) === resolvedCategoryId)
        : null;

      if (matchingListing) {
        const existingId = matchingListing.providerServiceId || matchingListing.id;
        await providersApi.updateListing(existingId, listingPayload);
      } else {
        await providersApi.createListing(listingPayload);
      }

      const [sh, sm] = startTime.split(':').map(Number);
      const [eh, em] = endTime.split(':').map(Number);
      const startMin = sh * 60 + sm;
      const endMin = eh * 60 + em;
      const rules = preferredDays.map((dayOfWeek) => ({
        dayOfWeek,
        startMinute: startMin,
        endMinute: endMin,
      }));
      await availabilityApi.saveRules(rules);

      const updatedProfile = await providersApi.getMyProfile().catch(() => profRes);
      await refreshUser();
      if (typeof setActiveMode === 'function') {
        setActiveMode('provider');
      }
      setSubmitResult(updatedProfile || profRes);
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
    <div className="min-vh-100 d-flex flex-column" style={{ backgroundColor: 'var(--av-cream-alt)' }}>
      <header className="bg-white border-bottom py-3" style={{ borderColor: 'var(--av-border)' }}>
        <div className="container d-flex flex-wrap align-items-center justify-content-between gap-3">
          <div className="d-flex align-items-center" style={{ flex: '1 1 0' }}>
            <Link to="/" className="text-decoration-none">
              <BrandLogo />
            </Link>
          </div>

          <nav aria-label="Onboarding progress" className="d-flex align-items-center justify-content-center gap-2 gap-md-3">
            {STEPS.map((s, idx) => {
              const isDone = step > s.num;
              const isActive = step === s.num;
              return (
                <div key={s.num} className="d-flex align-items-center gap-2">
                  <button
                    type="button"
                    onClick={() => {
                      if (isDone) {
                        setValidationError(null);
                        setStep(s.num);
                      }
                    }}
                    disabled={!isDone}
                    className={`d-inline-flex align-items-center gap-2 border-0 bg-transparent p-0 ${
                      isDone ? 'cursor-pointer' : ''
                    }`}
                    style={{ cursor: isDone ? 'pointer' : 'default' }}
                    aria-current={isActive ? 'step' : undefined}
                  >
                    <span
                      className={`av-stepper-dot d-inline-flex align-items-center justify-content-center ${
                        isActive ? 'is-active' : isDone ? 'is-done' : ''
                      }`}
                      style={{ width: 22, height: 22, fontSize: '0.72rem', fontWeight: 700 }}
                    >
                      {isDone ? (
                        <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="#ffffff" strokeWidth="3" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                          <polyline points="20 6 9 17 4 12" />
                        </svg>
                      ) : (
                        <span style={{ color: isActive ? 'var(--av-aubergine)' : 'var(--av-muted)' }}>
                          {s.num}
                        </span>
                      )}
                    </span>
                    <span
                      className={`small d-none d-md-inline ${
                        isActive ? 'fw-bold text-dark' : isDone ? 'fw-semibold text-dark' : 'text-muted'
                      }`}
                    >
                      {s.label}
                    </span>
                  </button>
                  {idx < STEPS.length - 1 && (
                    <div
                      className={`av-stepper-line ${isDone ? 'is-done' : ''}`}
                      style={{ width: 'clamp(44px, 6vw, 88px)', height: '2.5px' }}
                    />
                  )}
                </div>
              );
            })}
          </nav>

          <div className="d-flex align-items-center justify-content-end" style={{ flex: '1 1 0' }}>
            <Link to="/" className="av-btn av-btn-ghost btn-sm px-3 text-decoration-none">
              Exit
            </Link>
          </div>
        </div>
      </header>

      <main className="container py-4 py-md-5 flex-grow-1">
        <ErrorBanner error={loadError} onRetry={loadReferenceData} />
        {submitResult ? (
          <div className="av-card-lg p-4 p-md-5 mx-auto text-center" style={{ maxWidth: 560 }}>
            <div className="av-tag av-tag-success mb-3">Profile saved</div>
            <h1 className="h3 fw-bold mb-2">Your provider profile is ready</h1>
            <p className="text-muted mb-4">
              Status: <strong>{submitResult.profileStatus || 'Saved'}</strong>. You can now manage your
              availability, listings, and incoming requests from your Provider Dashboard.
            </p>
            <div className="d-flex flex-wrap justify-content-center gap-3">
              <Link to="/provider/dashboard" className="av-btn av-btn-aubergine av-btn-press">
                Open Provider Dashboard
              </Link>
              <Link to="/provider/availability" className="av-btn av-btn-outline av-btn-press">
                Manage availability
              </Link>
            </div>
          </div>
        ) : (
          <div className="row g-4 align-items-stretch">
            <div className="col-lg-8 d-flex">
              <form
                onSubmit={handleSubmit}
                className="bg-white border rounded-4 p-4 p-md-5 av-step-enter w-100 d-flex flex-column"
                style={{ borderColor: 'var(--av-border)', boxShadow: 'var(--av-shadow-sm)' }}
                key={step}
              >
                <div className="d-flex align-items-center justify-content-between gap-2 mb-2">
                  <span className="av-tag av-tag-aubergine">
                    Step {step} of {STEPS.length}
                  </span>
                  {categoryId && (
                    <span className="small fw-semibold text-muted">{selectedCategoryName}</span>
                  )}
                </div>

                {step === 1 && (
                  <div className="d-flex flex-column gap-3 mt-2">
                    <div>
                      <h1 className="av-serif-heading h2 mb-1">Where do you work?</h1>
                      <p className="text-muted small mb-0">
                        Set your base city, area, and service radius so nearby customers can find you.
                      </p>
                    </div>

                    <LocationSelector
                      city={selectedCity}
                      area={selectedArea}
                      required
                      onChange={(loc) => {
                        setLocationMode('area');
                        setSelectedCity(loc.city);
                        setSelectedArea(loc.area);
                        setSelectedAreaCoords(
                          loc.latitude != null && loc.longitude != null
                            ? {
                                latitude: Number(loc.latitude),
                                longitude: Number(loc.longitude),
                                label: loc.label || `${loc.area}, ${loc.city}`,
                              }
                            : null
                        );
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
                        className="form-select av-select av-select-pill"
                        value={categoryId}
                        onChange={(e) => {
                          setSkills([]);
                          setSkillsError(null);
                          setSkillsLoading(Boolean(e.target.value));
                          setSelectedSkillIds([]);
                          setCategoryId(e.target.value);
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
                      {categoryId ? `Showing skills for ${selectedCategoryName} only.` : 'Select a category to load its skills.'}
                    </p>

                    {skillsLoading ? (
                      <div className="small text-muted" role="status">Loading skills...</div>
                    ) : skillsError ? (
                      <div className="alert alert-danger small mb-0">Could not load skills for this category. Try selecting the category again.</div>
                    ) : !categoryId ? (
                      <div className="small text-muted">Choose a service category to continue.</div>
                    ) : skills.length === 0 ? (
                      <div className="small text-muted">No skills are currently available for this category.</div>
                    ) : (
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
                    )}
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
                      <label htmlFor="onb-list-title" className="form-label small fw-semibold">
                        Listing title
                      </label>
                      <input
                        id="onb-list-title"
                        type="text"
                        maxLength={150}
                        className="av-input av-input-pill"
                        placeholder={`e.g. ${selectedCategoryName} Service`}
                        value={listingTitle}
                        onChange={(e) => setListingTitle(e.target.value)}
                      />
                    </div>

                    <div className="row g-3">
                      <div className="col-md-5">
                        <label htmlFor="onb-price-model" className="form-label small fw-semibold">
                          Pricing model
                        </label>
                        <select
                          id="onb-price-model"
                          className="form-select av-select av-select-pill"
                          value={priceModel}
                          onChange={(e) => setPriceModel(e.target.value)}
                        >
                          <option value="Fixed">Fixed price</option>
                          <option value="Starting">Starting from</option>
                          <option value="Hourly">Hourly rate</option>
                          <option value="Quote">Quote after review</option>
                        </select>
                      </div>
                      <div className="col-md-7">
                        <label htmlFor="onb-price" className="form-label small fw-semibold">
                          {priceModel === 'Quote' ? 'Price (optional for Quote)' : 'Price (PKR)'}
                        </label>
                        <input
                          id="onb-price"
                          type="number"
                          min="0"
                          disabled={priceModel === 'Quote'}
                          className="av-input av-input-pill"
                          placeholder="e.g. 2500"
                          value={priceModel === 'Quote' ? '' : basePrice}
                          onChange={(e) => setBasePrice(e.target.value)}
                        />
                      </div>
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

                <div
                  className="d-flex align-items-center justify-content-between mt-auto pt-4 border-top"
                  style={{ borderColor: 'var(--av-border)' }}
                >
                  {step > 1 ? (
                    <button
                      type="button"
                      onClick={() => {
                        setValidationError(null);
                        setStep((s) => s - 1);
                      }}
                      className="av-btn av-btn-ghost av-btn-press"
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
                      Continue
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

            <div className="col-lg-4 d-flex">
              <aside
                className="av-card overflow-hidden bg-white w-100 d-flex flex-column"
                style={{ borderColor: 'var(--av-border)' }}
              >
                <div
                  className="av-card-gradient p-4 d-flex flex-column justify-content-end"
                  style={{ minHeight: 120, borderRadius: 0 }}
                >
                  <div className="small opacity-75">Live preview</div>
                  <div className="av-serif-heading h5 mb-0 mt-1 text-white">
                    {selectedCategoryName}
                  </div>
                </div>

                <div className="p-4 d-flex flex-column flex-grow-1">
                  <div className="d-flex flex-column gap-3 small">
                    <div className="d-flex align-items-start justify-content-between gap-2">
                      <div>
                        <div className="text-muted">Location (up to {serviceRadiusKm || 10} km)</div>
                        <div className="fw-semibold text-dark">
                          {selectedAreaName}
                          {addressText ? ` · ${addressText}` : ''}
                        </div>
                      </div>
                      {step > 1 && (
                        <button
                          type="button"
                          onClick={() => setStep(1)}
                          className="btn btn-link btn-sm p-0 text-decoration-none fw-semibold"
                          style={{ color: 'var(--av-aubergine)' }}
                        >
                          Edit
                        </button>
                      )}
                    </div>

                    <div className="d-flex align-items-start justify-content-between gap-2 pt-2 border-top" style={{ borderColor: 'var(--av-border)' }}>
                      <div>
                        <div className="text-muted">Skills</div>
                        <div className="fw-semibold text-dark">
                          {selectedSkillNames.length > 0
                            ? selectedSkillNames.join(', ')
                            : 'Select skills in step 2'}
                        </div>
                      </div>
                      {step > 2 && (
                        <button
                          type="button"
                          onClick={() => setStep(2)}
                          className="btn btn-link btn-sm p-0 text-decoration-none fw-semibold"
                          style={{ color: 'var(--av-aubergine)' }}
                        >
                          Edit
                        </button>
                      )}
                    </div>

                    <div className="pt-2 border-top" style={{ borderColor: 'var(--av-border)' }}>
                      <div className="text-muted">Date and time</div>
                      <div className="fw-semibold text-dark">
                        {preferredDays.length} days/week &middot; {startTime} – {endTime} PKT
                      </div>
                    </div>

                    <div className="pt-2 border-top" style={{ borderColor: 'var(--av-border)' }}>
                      <div className="text-muted">Starting budget</div>
                      <div className="fw-semibold text-dark">
                        {basePrice ? formatPkr(basePrice) : 'Quote required'}
                      </div>
                    </div>
                  </div>
                </div>
              </aside>
            </div>
          </div>
        )}
      </main>
    </div>
  );
}
