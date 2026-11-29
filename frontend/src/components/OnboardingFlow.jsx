import { useEffect, useMemo, useState } from 'react'
import { get, post, put, unwrap, money } from '../lib/api'
import { toUtcSecond } from '../lib/format'
import {
  findAreaCoordinates,
  inferCityAndAreaFromProfile,
  resolveBackendAreaId,
} from '../data/pakistanLocations'
import LocationSelector from './LocationSelector'

const DAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday']

const DEFAULT_WEEKLY_RULES = [
  { dayOfWeek: 1, startMinute: 540, endMinute: 1080 },
  { dayOfWeek: 2, startMinute: 540, endMinute: 1080 },
  { dayOfWeek: 3, startMinute: 540, endMinute: 1080 },
  { dayOfWeek: 4, startMinute: 540, endMinute: 1080 },
  { dayOfWeek: 5, startMinute: 540, endMinute: 1080 },
]

function formatMinute(m) {
  return `${String(Math.floor(m / 60)).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`
}

/**
 * Shared PDF-matched onboarding shell (Pages 6, 7, 8):
 * - Top step progress dots + active step label
 * - Left white card with step heading, form body, Back / Continue controls
 * - Right summary card with gradient header and live details
 */
export function OnboardingShell({
  steps,
  currentStep,
  heading,
  stepTitle,
  stepSubtitle,
  summaryTitle,
  summaryItems,
  error,
  canGoBack = true,
  backLabel = 'Back',
  nextLabel = 'Next',
  busy = false,
  onBack,
  onNext,
  children,
}) {
  return (
    <div className="pdf-onboarding">
      <div className="pdf-progress-bar" aria-label="Onboarding progress">
        <div className="pdf-progress-track">
          {steps.map((label, idx) => {
            const state = idx < currentStep ? 'done' : idx === currentStep ? 'active' : 'upcoming'
            return (
              <div className="pdf-progress-node" key={label}>
                <span className={`pdf-dot pdf-dot-${state}`} aria-current={idx === currentStep ? 'step' : undefined} />
                {idx < steps.length - 1 && (
                  <span className={`pdf-line ${idx < currentStep ? 'pdf-line-done' : ''}`} />
                )}
              </div>
            )
          })}
        </div>
        <div className="pdf-progress-caption">
          <strong>{currentStep + 1}:</strong> {steps[currentStep]}
        </div>
      </div>

      <div className="pdf-onboarding-grid">
        <section className="pdf-onboarding-card">
          <h2 className="pdf-onboarding-heading">{heading}</h2>
          <h3 className="pdf-step-title">{stepTitle}</h3>
          {stepSubtitle && <p className="pdf-step-subtitle">{stepSubtitle}</p>}

          {error && (
            <div className="inline-alert error" role="alert">
              {error}
            </div>
          )}

          <div className="pdf-step-body">{children}</div>

          <div className="pdf-step-actions">
            {canGoBack ? (
              <button type="button" className="btn btn-ghost" onClick={onBack} disabled={busy}>
                {backLabel}
              </button>
            ) : (
              <span />
            )}
            <button type="button" className="btn btn-primary pdf-next-btn" onClick={onNext} disabled={busy}>
              {busy ? 'Saving…' : nextLabel}
            </button>
          </div>
        </section>

        <aside className="pdf-summary-card">
          <div className="pdf-summary-art">
            <span>Availync</span>
            <small>Step {currentStep + 1} of {steps.length}</small>
          </div>
          <div className="pdf-summary-body">
            <h4>{summaryTitle}</h4>
            <div className="pdf-summary-list">
              {summaryItems.map(({ label, value }) => (
                <div className="pdf-summary-item" key={label}>
                  {value ? <strong>{value}</strong> : <span className="pdf-summary-placeholder">{label}</span>}
                  {value && <small>{label}</small>}
                </div>
              ))}
            </div>
          </div>
        </aside>
      </div>
    </div>
  )
}

/**
 * Multi-step Provider Onboarding Wizard matching PDF Pages 6, 7, 8.
 * Never defaults categoryId to AC & Appliance Technician; requires explicit selection.
 */
export function ProviderOnboardingWizard({
  initialProfile,
  initialListings = [],
  initialRules = [],
  notify,
  onComplete,
  onCancel,
}) {
  const [step, setStep] = useState(0)
  const [categories, setCategories] = useState([])
  const [skillOptions, setSkillOptions] = useState([])
  const [backendAreas, setBackendAreas] = useState([])
  const [stepError, setStepError] = useState('')
  const [busy, setBusy] = useState(false)

  const existingListing = initialListings[0] || null

  const [categoryId, setCategoryId] = useState(
    existingListing?.categoryId ? String(existingListing.categoryId) : ''
  )
  const [skillIds, setSkillIds] = useState(
    (existingListing?.skills || []).map((s) => Number(s.id || s.skillId))
  )
  const [listingTitle, setListingTitle] = useState(existingListing?.title || '')
  const [priceModel, setPriceModel] = useState(existingListing?.priceModel || 'Quote')
  const [priceAmount, setPriceAmount] = useState(
    existingListing?.priceAmount != null ? String(existingListing.priceAmount) : ''
  )
  const [listingDescription, setListingDescription] = useState(existingListing?.description || '')

  const inferredLocation = useMemo(
    () => inferCityAndAreaFromProfile(initialProfile, backendAreas),
    [initialProfile, backendAreas]
  )
  const [city, setCity] = useState('')
  const [area, setArea] = useState('')
  const [addressText, setAddressText] = useState(initialProfile?.addressText || '')
  const [serviceRadiusKm, setServiceRadiusKm] = useState(
    String(initialProfile?.serviceRadiusKm || 10)
  )

  const [experienceYears, setExperienceYears] = useState(
    initialProfile?.claimedExperienceYears != null
      ? String(initialProfile.claimedExperienceYears)
      : ''
  )
  const [bio, setBio] = useState(initialProfile?.bio || '')

  const [rules, setRules] = useState(
    initialRules.length > 0 ? initialRules : DEFAULT_WEEKLY_RULES
  )

  useEffect(() => {
    get('/api/catalogue/categories')
      .then((res) => setCategories(unwrap(res)))
      .catch(() => setCategories([]))
    get('/api/catalogue/areas')
      .then((res) => setBackendAreas(unwrap(res)))
      .catch(() => setBackendAreas([]))
  }, [])

  useEffect(() => {
    if (!categoryId) return
    get(`/api/catalogue/categories/${categoryId}/skills`)
      .then((res) => setSkillOptions(unwrap(res)))
      .catch(() => setSkillOptions([]))
  }, [categoryId])

  const effectiveCity = city || inferredLocation.city
  const effectiveArea = city ? area : inferredLocation.area
  const activeSkills = categoryId ? skillOptions : []

  const selectedCategory = categories.find(
    (c) => String(c.id || c.categoryId) === String(categoryId)
  )
  const categoryName = selectedCategory?.name || selectedCategory?.categoryName || ''

  const selectedSkillNames = activeSkills
    .filter((s) => skillIds.includes(Number(s.id || s.skillId)))
    .map((s) => s.name || s.skillName)

  const steps = ['Service & skills', 'Location', 'Experience & bio', 'Availability']

  const validateStep = (idx) => {
    setStepError('')
    if (idx === 0) {
      if (!categoryId) {
        setStepError('Please select your service category to continue.')
        return false
      }
      if (!listingTitle.trim()) {
        setStepError('Please enter a service title for your listing.')
        return false
      }
      if (priceModel !== 'Quote' && (!priceAmount || Number(priceAmount) <= 0)) {
        setStepError('Please enter a valid price in PKR or choose Quote.')
        return false
      }
    }
    if (idx === 1) {
      if (!effectiveCity) {
        setStepError('Please select your city.')
        return false
      }
      if (!effectiveArea) {
        setStepError(`Please select your area in ${effectiveCity}.`)
        return false
      }
      const radius = Number(serviceRadiusKm)
      if (!radius || radius < 1 || radius > 200) {
        setStepError('Service radius must be between 1 and 200 km.')
        return false
      }
    }
    if (idx === 2) {
      const yrs = Number(experienceYears === '' ? 0 : experienceYears)
      if (Number.isNaN(yrs) || yrs < 0 || yrs > 80) {
        setStepError('Years of experience must be between 0 and 80.')
        return false
      }
    }
    if (idx === 3) {
      if (rules.length === 0) {
        setStepError('Enable at least one day of weekly availability so customers can book you.')
        return false
      }
      for (const r of rules) {
        if (r.endMinute <= r.startMinute) {
          setStepError('Each enabled day must have an end time after its start time.')
          return false
        }
      }
    }
    return true
  }

  const handleNext = async () => {
    if (!validateStep(step)) return
    if (step < steps.length - 1) {
      setStep((s) => s + 1)
      return
    }

    const coords = findAreaCoordinates(effectiveCity, effectiveArea)
    if (!coords) {
      setStepError('Please choose a valid city and area.')
      return
    }
    const backendAreaId = resolveBackendAreaId(effectiveCity, effectiveArea, backendAreas)

    setBusy(true)
    try {
      const profileBody = {
        bio: bio.trim() || null,
        claimedExperienceYears: experienceYears === '' ? 0 : Number(experienceYears),
        areaId: backendAreaId,
        addressText: addressText.trim() || `${effectiveArea}, ${effectiveCity}`,
        latitude: backendAreaId ? null : coords.latitude,
        longitude: backendAreaId ? null : coords.longitude,
        serviceRadiusKm: Number(serviceRadiusKm),
      }
      await put('/api/provider/profile', profileBody)

      const listingBody = {
        categoryId: Number(categoryId),
        title: listingTitle.trim(),
        description: listingDescription.trim() || null,
        priceModel,
        priceAmount: priceModel === 'Quote' ? null : Number(priceAmount),
        isActive: true,
        skillIds: skillIds.map(Number),
      }
      if (existingListing?.id && Number(existingListing.categoryId) === Number(categoryId)) {
        await put(`/api/provider/listings/${existingListing.id}`, listingBody)
      } else {
        await post('/api/provider/listings', listingBody)
      }

      await put('/api/provider/availability/rules', { rules })

      notify?.('Your provider profile, service listing, and availability are now live.')
      onComplete?.()
    } catch (err) {
      setStepError(err.message || 'Could not complete provider onboarding. Please review your details.')
    } finally {
      setBusy(false)
    }
  }

  const toggleDay = (day, enabled) => {
    setRules((old) =>
      enabled
        ? [...old, { dayOfWeek: day, startMinute: 540, endMinute: 1080 }]
        : old.filter((r) => r.dayOfWeek !== day)
    )
  }

  const updateRuleTime = (day, key, value) => {
    const [h, m] = value.split(':').map(Number)
    if (Number.isNaN(h) || Number.isNaN(m)) return
    const minute = h * 60 + m
    setRules((old) => old.map((r) => (r.dayOfWeek === day ? { ...r, [key]: minute } : r)))
  }

  const summaryItems = [
    {
      label: 'Service category',
      value: categoryName || '',
    },
    {
      label: 'Skills',
      value: selectedSkillNames.length > 0 ? selectedSkillNames.join(', ') : '',
    },
    {
      label: 'Location',
      value: effectiveArea && effectiveCity ? `${effectiveArea}, ${effectiveCity}` : effectiveCity || '',
    },
    {
      label: 'Pricing',
      value:
        priceModel === 'Quote'
          ? 'Quote required'
          : priceAmount
            ? `${priceModel} · ${money(Number(priceAmount))}`
            : '',
    },
    {
      label: 'Availability',
      value: rules.length > 0 ? `${rules.length} day${rules.length === 1 ? '' : 's'} / week` : '',
    },
  ]

  return (
    <OnboardingShell
      steps={steps}
      currentStep={step}
      heading={categoryName || 'Set up your provider profile'}
      stepTitle={
        step === 0
          ? '1. Which service do you offer?*'
          : step === 1
            ? '2. Your service location*'
            : step === 2
              ? '3. Experience & introduction'
              : '4. Your weekly hours (PKT)*'
      }
      stepSubtitle={
        step === 0
          ? 'Select your primary service category and the skills you provide.'
          : step === 1
            ? 'Choose your city and primary area across Pakistan.'
            : step === 2
              ? 'Help customers understand your background and approach.'
              : 'Toggle the days you are available for customer bookings.'
      }
      summaryTitle="Details for your customers"
      summaryItems={summaryItems}
      error={stepError}
      canGoBack={step > 0 || Boolean(onCancel)}
      backLabel={step === 0 ? 'Cancel' : 'Back'}
      nextLabel={step === steps.length - 1 ? 'Complete setup' : 'Next'}
      busy={busy}
      onBack={() => (step === 0 ? onCancel?.() : setStep((s) => s - 1))}
      onNext={handleNext}
    >
      {step === 0 && (
        <div className="pdf-form-stack">
          <label className="field field-pill">
            <span>Service category *</span>
            <select
              aria-label="Service category"
              value={categoryId}
              onChange={(e) => {
                setCategoryId(e.target.value)
                setSkillIds([])
              }}
            >
              <option value="">Choose a service category</option>
              {categories.map((c) => (
                <option key={c.id || c.categoryId} value={c.id || c.categoryId}>
                  {c.name || c.categoryName}
                </option>
              ))}
            </select>
          </label>

          {activeSkills.length > 0 && (
            <div className="skill-picker">
              <strong>Skills included for {categoryName}</strong>
              <div className="chip-list">
                {activeSkills.map((s) => {
                  const id = Number(s.id || s.skillId)
                  return (
                    <label className="check-chip" key={id}>
                      <input
                        type="checkbox"
                        checked={skillIds.includes(id)}
                        onChange={(e) =>
                          setSkillIds((prev) =>
                            e.target.checked ? [...prev, id] : prev.filter((x) => x !== id)
                          )
                        }
                      />
                      {s.name || s.skillName}
                    </label>
                  )
                })}
              </div>
            </div>
          )}

          <div className="form-grid">
            <label className="field field-pill">
              <span>Service title *</span>
              <input
                value={listingTitle}
                onChange={(e) => setListingTitle(e.target.value)}
                maxLength={150}
                placeholder="e.g. Home wiring & inverter setup"
              />
            </label>
            <label className="field field-pill">
              <span>Pricing model</span>
              <select value={priceModel} onChange={(e) => setPriceModel(e.target.value)}>
                {['Quote', 'Fixed', 'Starting', 'Hourly'].map((m) => (
                  <option key={m} value={m}>
                    {m}
                  </option>
                ))}
              </select>
            </label>
          </div>

          {priceModel !== 'Quote' && (
            <label className="field field-pill">
              <span>Price (PKR) *</span>
              <input
                type="number"
                min="1"
                value={priceAmount}
                onChange={(e) => setPriceAmount(e.target.value)}
                placeholder="e.g. 2500"
              />
            </label>
          )}

          <label className="field">
            <span>Service description (optional)</span>
            <textarea
              rows={3}
              maxLength={2000}
              value={listingDescription}
              onChange={(e) => setListingDescription(e.target.value)}
              placeholder="Describe what is included in this service."
            />
          </label>
        </div>
      )}

      {step === 1 && (
        <div className="pdf-form-stack">
          <LocationSelector
            city={effectiveCity}
            area={effectiveArea}
            required
            pill
            onChange={(loc) => {
              setCity(loc.city)
              setArea(loc.area)
            }}
          />
          <div className="form-grid">
            <label className="field field-pill">
              <span>Street or landmark (optional)</span>
              <input
                value={addressText}
                onChange={(e) => setAddressText(e.target.value)}
                maxLength={300}
                placeholder="e.g. Main Boulevard, Block H"
              />
            </label>
            <label className="field field-pill">
              <span>Service radius (km) *</span>
              <input
                type="number"
                min="1"
                max="200"
                value={serviceRadiusKm}
                onChange={(e) => setServiceRadiusKm(e.target.value)}
              />
            </label>
          </div>
        </div>
      )}

      {step === 2 && (
        <div className="pdf-form-stack">
          <label className="field field-pill">
            <span>Years of experience</span>
            <input
              type="number"
              min="0"
              max="80"
              value={experienceYears}
              onChange={(e) => setExperienceYears(e.target.value)}
              placeholder="e.g. 5"
            />
          </label>
          <label className="field">
            <span>About you</span>
            <textarea
              rows={5}
              maxLength={1000}
              value={bio}
              onChange={(e) => setBio(e.target.value)}
              placeholder="Tell customers about your experience, tools, and reliability."
            />
          </label>
        </div>
      )}

      {step === 3 && (
        <div className="weekly-list">
          {DAYS.map((dayName, i) => {
            const rule = rules.find((r) => r.dayOfWeek === i)
            return (
              <div className="day-row" key={dayName}>
                <strong>{dayName}</strong>
                <label className="switch">
                  <input
                    type="checkbox"
                    checked={!!rule}
                    onChange={(e) => toggleDay(i, e.target.checked)}
                  />
                  <span />
                </label>
                {rule ? (
                  <>
                    <input
                      aria-label={`${dayName} start time`}
                      type="time"
                      value={formatMinute(rule.startMinute)}
                      onChange={(e) => updateRuleTime(i, 'startMinute', e.target.value)}
                    />
                    <span>to</span>
                    <input
                      aria-label={`${dayName} end time`}
                      type="time"
                      value={formatMinute(rule.endMinute)}
                      onChange={(e) => updateRuleTime(i, 'endMinute', e.target.value)}
                    />
                  </>
                ) : (
                  <span className="muted day-off">Day off</span>
                )}
              </div>
            )
          })}
        </div>
      )}
    </OnboardingShell>
  )
}

/**
 * Multi-step Customer Service Request / Onboarding Wizard matching PDF Pages 6, 7, 8
 * and Search Results (Page 3). Never defaults to AC & Appliance Technician.
 */
export function CustomerRequestWizard({
  categories = [],
  initialQuery = '',
  notify,
  onSelectProvider,
  onRequireAuth,
}) {
  const [step, setStep] = useState(0)
  const [stepError, setStepError] = useState('')
  const [busy, setBusy] = useState(false)

  const [description, setDescription] = useState(initialQuery)
  const [suggestions, setSuggestions] = useState([])
  const [categoryId, setCategoryId] = useState('')
  const [skillOptions, setSkillOptions] = useState([])
  const [skills, setSkills] = useState([])

  const [city, setCity] = useState('')
  const [area, setArea] = useState('')
  const [lat, setLat] = useState('')
  const [lng, setLng] = useState('')
  const [addressText, setAddressText] = useState('')

  const [requestedDate, setRequestedDate] = useState('')
  const [requestedStart, setRequestedStart] = useState('')
  const [requestedEnd, setRequestedEnd] = useState('')
  const [budget, setBudget] = useState('')
  const [radius, setRadius] = useState('10')
  const [rating, setRating] = useState('')

  const [results, setResults] = useState([])
  const [diagnosis, setDiagnosis] = useState(null)
  const [lastQuery, setLastQuery] = useState(null)

  useEffect(() => {
    if (!categoryId) return
    get(`/api/catalogue/categories/${categoryId}/skills`)
      .then((res) => setSkillOptions(unwrap(res)))
      .catch((err) => notify?.(err.message, 'error'))
  }, [categoryId, notify])

  const activeSkills = categoryId ? skillOptions : []

  const selectedCategory = categories.find(
    (c) => String(c.id || c.categoryId) === String(categoryId)
  )
  const categoryName = selectedCategory?.name || selectedCategory?.categoryName || ''

  const selectedSkillNames = activeSkills
    .filter((s) => skills.includes(String(s.id || s.skillId)))
    .map((s) => s.name || s.skillName)

  const describe = async () => {
    try {
      const r = await post('/api/search/describe', { description })
      setSuggestions(r.suggestions || [])
      if (!r.suggestions?.length) {
        notify?.('We could not match those words to a catalogue category. Choose a category below.', 'error')
      }
    } catch (e) {
      notify?.(e.message, 'error')
    }
  }

  const runSearch = async () => {
    setBusy(true)
    try {
      const query = {
        categoryId: Number(categoryId),
        requiredSkillIds: skills.map(Number),
        customerLatitude: Number(lat),
        customerLongitude: Number(lng),
        searchRadiusKm: Number(radius),
        requestedStartUtc: requestedDate ? toUtcSecond(`${requestedDate}T${requestedStart}:00`) : null,
        requestedEndUtc: requestedDate ? toUtcSecond(`${requestedDate}T${requestedEnd}:00`) : null,
        budget: budget ? Number(budget) : null,
        minRating: rating ? Number(rating) : null,
        topK: 20,
      }
      setLastQuery(query)
      const r = await post('/api/search', query)
      setResults(r.results || [])
      setDiagnosis(
        r.diagnosis ? { ...r.diagnosis, relaxationSuggestions: r.relaxationSuggestions } : null
      )
      setStep(3)
    } catch (e) {
      setStepError(e.message || 'Search failed. Please check your criteria.')
    } finally {
      setBusy(false)
    }
  }

  const applyRelaxation = async (suggestion) => {
    if (!lastQuery || !suggestion?.overrides) return
    setBusy(true)
    try {
      const result = await post('/api/search/relaxed', {
        query: lastQuery,
        acceptedRelaxations: suggestion.overrides,
      })
      setResults(result.results || [])
      setDiagnosis(
        result.diagnosis
          ? { ...result.diagnosis, relaxationSuggestions: result.relaxationSuggestions }
          : null
      )
    } catch (e) {
      notify?.(e.message, 'error')
    } finally {
      setBusy(false)
    }
  }

  const steps = ['Service & skills', 'Location', 'Time & budget', 'Find providers']

  const validateStep = (idx) => {
    setStepError('')
    if (idx === 0) {
      if (!categoryId) {
        setStepError('Please choose a service category to continue.')
        return false
      }
    }
    if (idx === 1) {
      if (!lat || !lng) {
        setStepError('Please select your city and area, or use your current location.')
        return false
      }
    }
    if (idx === 2) {
      if (
        (requestedDate || requestedStart || requestedEnd) &&
        (!requestedDate || !requestedStart || !requestedEnd || requestedEnd <= requestedStart)
      ) {
        setStepError('Choose a date, start time, and later end time together.')
        return false
      }
    }
    return true
  }

  const handleNext = () => {
    if (!validateStep(step)) return
    if (step < 2) {
      setStep((s) => s + 1)
    } else if (step === 2) {
      runSearch()
    }
  }

  const summaryItems = [
    {
      label: 'Service',
      value: categoryName || '',
    },
    {
      label: 'Location',
      value: area && city ? `${area}, ${city}` : lat && lng ? 'GPS location' : '',
    },
    {
      label: 'Skills',
      value: selectedSkillNames.length > 0 ? selectedSkillNames.join(', ') : '',
    },
    {
      label: 'Date and time',
      value: requestedDate ? `${requestedDate} · ${requestedStart}–${requestedEnd}` : '',
    },
    {
      label: 'Budget',
      value: budget ? money(Number(budget)) : '',
    },
  ]

  if (step === 3) {
    return (
      <div className="pdf-results-wrap">
        <div className="pdf-results-header">
          <div>
            <span className="eyebrow">SEARCH RESULTS</span>
            <h2>
              {categoryName
                ? `${categoryName} professionals${area ? ` near ${area}` : ''}`
                : 'Matching professionals'}
            </h2>
          </div>
          <div className="pdf-results-actions">
            <button type="button" className="btn btn-outline" onClick={() => setStep(2)}>
              Edit filters
            </button>
            <button
              type="button"
              className="btn btn-ghost"
              onClick={() => {
                setCategoryId('')
                setSkills([])
                setResults([])
                setDiagnosis(null)
                setStep(0)
              }}
            >
              Reset
            </button>
          </div>
        </div>

        {results.length > 0 ? (
          <div className="results-block">
            {results.map((r, i) => {
              const provider = r.provider || {}
              return (
                <article className="provider-card" key={r.providerUserId || provider.id || i}>
                  <div className="provider-avatar">
                    {(provider.name || 'P').slice(0, 1).toUpperCase()}
                  </div>
                  <div className="provider-info">
                    <div className="provider-top">
                      <div>
                        <h3>{provider.name || 'Local professional'}</h3>
                        <div className="rating-line">
                          ★ {provider.rating ?? 'New'} <span>({provider.reviewCount ?? 0} reviews)</span>
                        </div>
                      </div>
                      <span className="badge">Match #{i + 1}</span>
                    </div>
                    <p>
                      {provider.completedJobs ?? 0} completed Availync jobs ·{' '}
                      {r.distanceKm != null ? `${Number(r.distanceKm).toFixed(1)} km away` : 'Distance unavailable'}
                    </p>
                    <div className="reason-list">
                      {(r.reasons || []).slice(0, 3).map((reason, ri) => (
                        <span key={ri}>
                          {typeof reason === 'string' ? reason : reason.description || reason.reason}
                        </span>
                      ))}
                    </div>
                  </div>
                  <div className="provider-action">
                    <strong>{money(r.quotedPrice)}</strong>
                    <button
                      type="button"
                      className="btn btn-primary"
                      onClick={() =>
                        onRequireAuth
                          ? onRequireAuth()
                          : onSelectProvider?.(r, {
                              categoryId: Number(categoryId),
                              city,
                              area,
                              lat,
                              lng,
                              addressText,
                              date: requestedDate,
                              start: requestedStart,
                              end: requestedEnd,
                              budget,
                              description,
                            })
                      }
                    >
                      Request estimate
                    </button>
                  </div>
                </article>
              )
            })}
          </div>
        ) : (
          <div className="panel">
            <h3>Why not found?</h3>
            <p className="muted">
              {diagnosis?.explanation ||
                diagnosis?.limitingRequirement ||
                'No providers matched all of your current requirements.'}
            </p>
            {(diagnosis?.relaxationSuggestions || []).length > 0 && (
              <div className="relaxation-list">
                <b>Try adjusting your search</b>
                {diagnosis.relaxationSuggestions.map((s, i) => (
                  <button
                    key={i}
                    type="button"
                    disabled={!s.overrides || busy}
                    onClick={() => applyRelaxation(s)}
                  >
                    {s.description} <span>{s.providerCount} providers</span>
                  </button>
                ))}
              </div>
            )}
          </div>
        )}
      </div>
    )
  }

  return (
    <OnboardingShell
      steps={steps}
      currentStep={step}
      heading={categoryName || 'Find a trusted professional'}
      stepTitle={
        step === 0
          ? '1. Which service do you need?*'
          : step === 1
            ? '2. Your location*'
            : '3. When do you need it?'
      }
      stepSubtitle={
        step === 0
          ? 'Describe your task or choose a service category and skills directly.'
          : step === 1
            ? 'Select your city and area so we only show professionals near you.'
            : 'Add your preferred schedule, budget, and search radius.'
      }
      summaryTitle="Details for your provider"
      summaryItems={summaryItems}
      error={stepError}
      canGoBack={step > 0}
      nextLabel={step === 2 ? 'Find providers' : 'Next'}
      busy={busy}
      onBack={() => setStep((s) => s - 1)}
      onNext={handleNext}
    >
      {step === 0 && (
        <div className="pdf-form-stack">
          <label className="field">
            <span>Describe your problem (optional)</span>
            <textarea
              rows={2}
              maxLength={1000}
              value={description}
              onChange={(e) => setDescription(e.target.value)}
              placeholder="e.g. Kitchen sink pipe is leaking and needs repair tomorrow"
            />
          </label>
          <div className="pdf-inline-row">
            <small className="muted">{description.length}/1000 characters</small>
            <button
              type="button"
              className="btn btn-outline btn-sm"
              disabled={description.trim().length < 5}
              onClick={describe}
            >
              Suggest category
            </button>
          </div>
          {suggestions.length > 0 && (
            <div className="suggestions">
              <strong>Suggested categories</strong>
              {suggestions.map((s) => (
                <button
                  type="button"
                  key={s.categoryId}
                  onClick={() => {
                    setCategoryId(String(s.categoryId))
                    setSkills([])
                  }}
                >
                  {s.categoryName}
                  <span>{s.matchedTerms?.join(' · ')}</span>
                </button>
              ))}
            </div>
          )}

          <label className="field field-pill">
            <span>Service category *</span>
            <select
              aria-label="Service category"
              value={categoryId}
              onChange={(e) => {
                setCategoryId(e.target.value)
                setSkills([])
              }}
            >
              <option value="">Choose a service category</option>
              {categories.map((c) => (
                <option key={c.id || c.categoryId} value={c.id || c.categoryId}>
                  {c.name || c.categoryName}
                </option>
              ))}
            </select>
          </label>

          {activeSkills.length > 0 && (
            <div className="skill-picker">
              <strong>Showing skills for {categoryName} only</strong>
              <div className="chip-list">
                {activeSkills.map((s) => {
                  const id = String(s.id || s.skillId)
                  return (
                    <label className="check-chip" key={id}>
                      <input
                        type="checkbox"
                        checked={skills.includes(id)}
                        onChange={(e) =>
                          setSkills((v) =>
                            e.target.checked ? [...v, id] : v.filter((x) => x !== id)
                          )
                        }
                      />
                      {s.name || s.skillName}
                    </label>
                  )
                })}
              </div>
            </div>
          )}
        </div>
      )}

      {step === 1 && (
        <div className="pdf-form-stack">
          <LocationSelector
            city={city}
            area={area}
            required
            pill
            onChange={(loc) => {
              setCity(loc.city)
              setArea(loc.area)
              setLat(loc.latitude != null ? String(loc.latitude) : '')
              setLng(loc.longitude != null ? String(loc.longitude) : '')
            }}
          />
          <label className="field field-pill">
            <span>Street or landmark (optional)</span>
            <input
              value={addressText}
              onChange={(e) => setAddressText(e.target.value)}
              maxLength={300}
              placeholder="e.g. Street 4, Phase 2"
            />
          </label>
          <div className="pdf-inline-row">
            <button
              type="button"
              className="btn btn-outline btn-sm"
              onClick={() =>
                navigator.geolocation?.getCurrentPosition(
                  (pos) => {
                    setLat(String(pos.coords.latitude))
                    setLng(String(pos.coords.longitude))
                    notify?.('Current GPS coordinates applied.')
                  },
                  () => notify?.('Location access was not available. Select your city and area above.', 'error'),
                  { enableHighAccuracy: true, timeout: 10000 }
                )
              }
            >
              Use my location
            </button>
            {lat && lng && (
              <small className="muted">
                Coordinates ready ({Number(lat).toFixed(3)}, {Number(lng).toFixed(3)})
              </small>
            )}
          </div>
        </div>
      )}

      {step === 2 && (
        <div className="pdf-form-stack">
          <div className="form-grid">
            <label className="field field-pill">
              <span>Date</span>
              <input
                type="date"
                value={requestedDate}
                onChange={(e) => setRequestedDate(e.target.value)}
              />
            </label>
            <label className="field field-pill">
              <span>Budget (PKR)</span>
              <input
                type="number"
                min="0"
                value={budget}
                onChange={(e) => setBudget(e.target.value)}
                placeholder="e.g. 3000"
              />
            </label>
            <label className="field field-pill">
              <span>Start time (Pakistan time)</span>
              <input
                type="time"
                value={requestedStart}
                onChange={(e) => setRequestedStart(e.target.value)}
              />
            </label>
            <label className="field field-pill">
              <span>End time (Pakistan time)</span>
              <input
                type="time"
                value={requestedEnd}
                onChange={(e) => setRequestedEnd(e.target.value)}
              />
            </label>
            <label className="field field-pill">
              <span>Radius</span>
              <select value={radius} onChange={(e) => setRadius(e.target.value)}>
                {[5, 10, 15, 20, 30, 50].map((x) => (
                  <option key={x} value={x}>
                    Up to {x} km
                  </option>
                ))}
              </select>
            </label>
            <label className="field field-pill">
              <span>Minimum rating</span>
              <select value={rating} onChange={(e) => setRating(e.target.value)}>
                <option value="">Any rating</option>
                {[3, 3.5, 4, 4.5].map((x) => (
                  <option key={x} value={x}>
                    {x}+ stars
                  </option>
                ))}
              </select>
            </label>
          </div>
        </div>
      )}
    </OnboardingShell>
  )
}
