import { useEffect, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import SearchRefinementModal from '../components/SearchRefinementModal.jsx';
import { ErrorBanner } from '../components/StateBanner.jsx';
import { catalogueApi } from '../services/catalogueApi.js';
import { searchApi } from '../services/searchApi.js';
import { useReveal } from '../utils/useReveal.js';

const CATEGORY_IMAGE_MAP = {
  electrician: '/images/explore/electrician.jpg',
  plumb: '/images/explore/plumber.jpg',
  ac: '/images/explore/ac-technician.jpg',
  hvac: '/images/explore/ac-technician.jpg',
  carpent: '/images/explore/carpenter.jpg',
  paint: '/images/explore/painter.jpg',
  auto: '/images/explore/mechanic.jpg',
  mechanic: '/images/explore/mechanic.jpg',
  computer: '/images/explore/computer-repair.jpg',
  it: '/images/explore/computer-repair.jpg',
  tutor: '/images/explore/tutor.jpg',
  design: '/images/explore/designer.jpg',
  tile: '/images/explore/tiler.jpg',
  mason: '/images/explore/tiler.jpg',
};

function getCategoryImage(name = '') {
  const lower = name.toLowerCase();
  const match = Object.entries(CATEGORY_IMAGE_MAP).find(([key]) => lower.includes(key));
  return match ? match[1] : '/images/explore/project-guides.jpg';
}

const FAQS = [
  {
    q: 'How does Availync rank professionals?',
    a: 'Every search result is ranked transparently by distance from your pin, verified completed jobs, customer ratings, real-time availability, and PKR budget fit—never paid ads.',
  },
  {
    q: 'Will my phone number be shared with multiple strangers?',
    a: 'No. You choose who to request an estimate from, and all arrival or scope coordination happens inside Availync Messages—zero spam calls.',
  },
  {
    q: 'How do PKR quotes and negotiations work?',
    a: 'Providers send structured PKR offers with proposed dates. You can accept, counter-offer, or decline directly from your Customer Dashboard.',
  },
  {
    q: 'What if my project needs more than one trade?',
    a: 'Use the Team Builder to pick 2 or more categories (like Electrician + Plumber + Painter) and Availync assembles a coordinated local crew within your combined budget.',
  },
  {
    q: 'How can skilled professionals join Availync?',
    a: 'Click Join as a pro, set your city/area, service radius, skills, weekly hours, and starting PKR rate in 3 quick steps.',
  },
];

const STRICT_CATEGORY_ALIASES = [
  { tokens: ['electrician', 'electrical', 'electric'], match: 'electric' },
  { tokens: ['plumber', 'plumbing'], match: 'plumb' },
  { tokens: ['ac', 'ac technician', 'ac repair', 'aircon', 'air conditioner', 'appliances', 'ac & appliances', 'fridge repair', 'refrigerator repair'], match: 'ac' },
  { tokens: ['carpenter', 'carpentry', 'woodwork'], match: 'carpent' },
  { tokens: ['painter', 'painting'], match: 'paint' },
  { tokens: ['mechanic', 'car mechanic', 'bike mechanic', 'auto mechanic'], match: 'mechanic' },
  { tokens: ['computer', 'computer repair', 'laptop repair', 'pc repair', 'it repair'], match: 'computer' },
  { tokens: ['tutor', 'tuition', 'math tutor', 'home tutor'], match: 'tutor' },
  { tokens: ['designer', 'graphic designer', 'ui designer', 'logo designer'], match: 'design' },
  { tokens: ['tiler', 'tile', 'tiles', 'marble'], match: 'tile' },
];

const NLP_STATEMENT_PATTERN =
  /\d|\b(i need|need a|need an|looking for|want a|my |not |is not|are not|leaking|broken|kharab|chahiye|chahye|chaheye|kal|aaj|parso|tomorrow|today|morning|afternoon|evening|night|subah|shaam|sham|raat|rat|dopahar|dopehar|bje|baje|bajay|bajey|baja|bjy|under|below|less than|within|near|around|mein|main|aana|karna|karwana|karwani|mujhe|mujhy|please|help me|someone|who can)\b/i;

function matchStrictCategory(categories, rawText) {
  const cleaned = String(rawText || '').trim();
  if (!cleaned) return { ok: false, reason: 'empty' };
  const lower = cleaned.toLowerCase();
  const wordCount = lower.split(/\s+/).filter(Boolean).length;

  if (wordCount > 3 || NLP_STATEMENT_PATTERN.test(lower) || /[.?!,]/.test(cleaned)) {
    return { ok: false, reason: 'nlp' };
  }

  const exact = categories.find((c) => c.name.toLowerCase() === lower);
  if (exact) return { ok: true, category: exact };

  const substr = categories.find(
    (c) => c.name.toLowerCase().includes(lower) || lower.includes(c.name.toLowerCase())
  );
  if (substr) return { ok: true, category: substr };

  const alias = STRICT_CATEGORY_ALIASES.find((entry) => entry.tokens.includes(lower));
  if (alias) {
    const found = categories.find((c) => c.name.toLowerCase().includes(alias.match));
    if (found) return { ok: true, category: found };
  }

  return { ok: false, reason: 'unknown' };
}

export default function LandingPage() {
  const navigate = useNavigate();
  const [query, setQuery] = useState('');
  const [searchError, setSearchError] = useState('');
  const [searchSuggestDescribe, setSearchSuggestDescribe] = useState(false);
  const [suggestions, setSuggestions] = useState([]);
  const [categories, setCategories] = useState([]);
  const [problemText, setProblemText] = useState('');
  const [describeResult, setDescribeResult] = useState(null);
  const [describeLoading, setDescribeLoading] = useState(false);
  const [describeError, setDescribeError] = useState(null);
  const [refineCategory, setRefineCategory] = useState(null);
  const [heroMode, setHeroMode] = useState('search');
  const [activeFeature, setActiveFeature] = useState(0);
  const [openFaq, setOpenFaq] = useState(0);

  const [sectionRef, sectionRevealClass] = useReveal();

  useEffect(() => {
    catalogueApi
      .getCategories()
      .then((data) => setCategories(Array.isArray(data) ? data : []))
      .catch(() => setCategories([]));
  }, []);

  useEffect(() => {
    const trimmed = query.trim();
    const timer = setTimeout(() => {
      if (trimmed.length < 1) {
        setSuggestions([]);
        return;
      }
      searchApi
        .autocomplete(trimmed, 'category', null, 6)
        .then((res) => setSuggestions(res?.suggestions || []))
        .catch(() => setSuggestions([]));
    }, 180);
    return () => clearTimeout(timer);
  }, [query]);

  const openRefineOrSearch = (catName) => {
    // Only open the category refinement modal when the user explicitly clicks a suggestion chip
    if (catName) {
      const matched = categories.find(
        (c) => c.name.toLowerCase() === catName.trim().toLowerCase()
      );
      if (matched) {
        setRefineCategory(matched);
        return;
      }
    }

    const target = (catName || query).trim();
    if (!target) {
      setSearchError('Please type a service category to search.');
      setSearchSuggestDescribe(false);
      return;
    }

    const strict = matchStrictCategory(categories, target);
    if (!strict.ok) {
      if (strict.reason === 'nlp') {
        setSearchError('Find a service searches by category only (e.g. Electrician, Plumber, AC & Appliances). Use "Describe your problem" for full sentences, times, or Roman Urdu requests.');
        setSearchSuggestDescribe(true);
      } else {
        setSearchError(`"${target}" didn't match a service category. Try Electrician, Plumber, AC & Appliances, or switch to "Describe your problem".`);
        setSearchSuggestDescribe(true);
      }
      return;
    }

    setSearchError('');
    setSearchSuggestDescribe(false);
    navigate(`/search?categoryId=${strict.category.id}`);
  };

  const handleSearchSubmit = (e) => {
    e.preventDefault();
    if (!query.trim()) {
      setSearchError('Please type something to search.');
      return;
    }
    openRefineOrSearch(null);
  };

  const handleDescribeSubmit = (e) => {
    e.preventDefault();
    setDescribeError(null);
    const trimmed = problemText.trim();
    if (trimmed.length < 5) {
      setDescribeError('Please describe your problem in at least 5 characters.');
      return;
    }
    navigate(`/search?nlq=${encodeURIComponent(trimmed)}`);
  };

  const handleQuickCategoryMatch = async () => {
    setDescribeError(null);
    const trimmed = problemText.trim();
    if (trimmed.length < 5) {
      setDescribeError('Please describe your problem in at least 5 characters.');
      return;
    }
    setDescribeLoading(true);
    try {
      const res = await searchApi.describeProblem(trimmed);
      setDescribeResult(res);
    } catch (err) {
      setDescribeError(err);
    } finally {
      setDescribeLoading(false);
    }
  };

  const features = [
    {
      title: 'Get to a hire faster.',
      desc: 'Describe the job in your own words and we match it to relevant service categories.',
      cardTitle: 'We can help with that.',
      previewTag: 'Problem Match',
      previewHeadline: '"My AC is not cooling properly"',
      previewImage: '/images/explore/ac-technician.jpg',
      previewChips: ['AC & HVAC Repair', 'Lahore · Within 5 km', 'Under PKR 3,000'],
      previewMetric: '14 verified pros ready today',
    },
    {
      title: 'Only see local, trusted pros.',
      desc: 'Results are filtered by your area or coordinates across Pakistan, radius, and real availability.',
      cardTitle: 'Verified availability & distance.',
      previewTag: 'Live Availability',
      previewHeadline: 'Gulberg III, Lahore · 5 km radius',
      previewImage: '/images/explore/electrician.jpg',
      previewChips: ['Free Today 4–7 PM', 'Verified ID', 'Active Now'],
      previewMetric: 'Zero spam calls or cold texts',
    },
    {
      title: 'See why a pro is ranked.',
      desc: 'Ratings, completed jobs, distance, and budget fit are shown transparently as reasons.',
      cardTitle: 'Every rank is explained.',
      previewTag: 'Transparent Score',
      previewHeadline: 'Top Match · Tariq Mahmood',
      previewImage: '/images/explore/plumber.jpg',
      previewChips: ['4.9 ★ (38 jobs)', '2.1 km away', 'Matches PKR budget'],
      previewMetric: 'Ranked by fit, never paid ads',
    },
  ];

  return (
    <div className="av-page-enter">

      <section className="av-hero">
        <div className="container">
          <div className="row align-items-center">
            <div className="col-lg-7 col-xl-6">
              <h1 className="av-hero-title mb-3">
                For every job Pakistan needs done.
              </h1>
              <p className="mb-4" style={{ color: 'rgba(255,255,255,0.88)', fontSize: '1.05rem', maxWidth: 500 }}>
                Find verified pros for repairs, lessons, and home projects — transparent ranking, real availability, zero spam calls.
              </p>

              <div className="av-card p-3 p-md-4 text-dark mb-4" style={{ maxWidth: 520 }}>
                <div className="d-flex align-items-center justify-content-between flex-wrap gap-2 mb-3">
                  <div className="av-hero-tabs" role="tablist" aria-label="Search mode">
                    <button
                      type="button"
                      role="tab"
                      aria-selected={heroMode === 'search'}
                      className={`av-hero-tab${heroMode === 'search' ? ' active' : ''}`}
                      onClick={() => setHeroMode('search')}
                    >
                      Find a service
                    </button>
                    <button
                      type="button"
                      role="tab"
                      aria-selected={heroMode === 'describe'}
                      className={`av-hero-tab${heroMode === 'describe' ? ' active' : ''}`}
                      onClick={() => setHeroMode('describe')}
                    >
                      Describe your problem
                    </button>
                  </div>
                </div>

                {heroMode === 'search' ? (
                  <form onSubmit={handleSearchSubmit}>
                    <label htmlFor="hero-search" className="visually-hidden">
                      Search for a provider
                    </label>
                    <div className="d-flex flex-column flex-sm-row gap-2">
                      <input
                        id="hero-search"
                        type="text"
                        className="av-input av-input-pill"
                        placeholder="Service or skill, e.g. Electrician, Plumber"
                        value={query}
                        onChange={(e) => {
                          setQuery(e.target.value);
                          if (searchError) {
                            setSearchError('');
                            setSearchSuggestDescribe(false);
                          }
                        }}
                      />
                      <button type="submit" className="av-btn av-btn-coral av-btn-press">
                        Search &rarr;
                      </button>
                    </div>
                    {searchError && (
                      <div className="small text-danger mt-2 px-2 fw-medium" role="alert">
                        <div>{searchError}</div>
                        {searchSuggestDescribe && query.trim().length > 0 && (
                          <button
                            type="button"
                            onClick={() => {
                              setProblemText(query.trim());
                              setHeroMode('describe');
                              setSearchError('');
                              setSearchSuggestDescribe(false);
                            }}
                            className="btn btn-link btn-sm p-0 mt-1 fw-bold text-decoration-underline"
                            style={{ color: 'var(--av-aubergine)' }}
                          >
                            Switch to Describe your problem &rarr;
                          </button>
                        )}
                      </div>
                    )}
                    {suggestions.length > 0 && (
                      <div className="d-flex flex-wrap gap-1 mt-2">
                        {suggestions.map((s) => (
                          <button
                            key={s}
                            type="button"
                            onClick={() => openRefineOrSearch(s)}
                            className="av-tag av-tag-aubergine border-0"
                            style={{ cursor: 'pointer' }}
                          >
                            {s}
                          </button>
                        ))}
                      </div>
                    )}
                  </form>
                ) : (
                  <form onSubmit={handleDescribeSubmit}>
                    <label htmlFor="hero-describe" className="visually-hidden">
                      Describe your problem
                    </label>
                    <textarea
                      id="hero-describe"
                      rows={2}
                      className="av-textarea mb-2"
                      placeholder="e.g. My AC is not cooling. Need someone tomorrow evening, under PKR 3,000."
                      value={problemText}
                      onChange={(e) => setProblemText(e.target.value)}
                    />
                    <div className="d-flex flex-column flex-sm-row gap-2">
                      <button
                        type="submit"
                        className="av-btn av-btn-coral av-btn-press flex-grow-1"
                      >
                        Find with AI &rarr;
                      </button>
                      <button
                        type="button"
                        disabled={describeLoading}
                        onClick={handleQuickCategoryMatch}
                        className="av-btn av-btn-outline av-btn-press flex-shrink-0"
                      >
                        {describeLoading ? 'Matching...' : 'Match categories'}
                      </button>
                    </div>
                  </form>
                )}

                <ErrorBanner error={describeError} />

                {describeResult && heroMode === 'describe' && (
                  <div className="mt-3 p-3 rounded-3" style={{ backgroundColor: 'var(--av-cream-alt)' }}>
                    <div className="fw-bold small mb-1">Matched categories:</div>
                    {describeResult.suggestions?.length > 0 ? (
                      <div className="d-flex flex-column gap-2">
                        {describeResult.suggestions.map((sug) => (
                          <button
                            key={sug.categoryId}
                            type="button"
                            onClick={() =>
                              navigate(`/search?categoryId=${sug.categoryId}`)
                            }
                            className="av-btn av-btn-outline av-btn-press justify-content-between w-100 py-2 px-3"
                          >
                            <span>{sug.categoryName}</span>
                            <span className="small text-muted">
                              {sug.matchedTerms?.join(', ')}
                            </span>
                          </button>
                        ))}
                      </div>
                    ) : (
                      <div className="small text-muted">
                        No exact catalogue keyword matched. Try browsing{' '}
                        <Link to="/explore" className="fw-semibold text-decoration-underline">
                          Explore categories
                        </Link>
                        .
                      </div>
                    )}
                  </div>
                )}
              </div>

              <div className="d-flex flex-wrap gap-4">
                <div>
                  <div className="fw-bold">Explained</div>
                  <div className="small" style={{ color: 'rgba(255,255,255,0.78)' }}>every rank has reasons</div>
                </div>
                <div>
                  <div className="fw-bold">Checked</div>
                  <div className="small" style={{ color: 'rgba(255,255,255,0.78)' }}>availability and radius</div>
                </div>
                <div>
                  <div className="fw-bold">Honest</div>
                  <div className="small" style={{ color: 'rgba(255,255,255,0.78)' }}>no match? we say why</div>
                </div>
              </div>
            </div>
          </div>
        </div>
      </section>

      <section ref={sectionRef} className={`py-5 bg-white ${sectionRevealClass}`}>
        <div className="container py-3">
          <div className="text-center mb-5">
            <span className="text-uppercase fw-bold small" style={{ color: 'var(--av-coral)', letterSpacing: '0.08em' }}>
              SMART MATCHING
            </span>
            <h2 className="av-serif-heading h2 mt-1 mb-2" style={{ color: 'var(--av-dark)' }}>
              Pros for every project in <span className="av-underline-coral">Pakistan.</span>
            </h2>
            <p className="text-muted mx-auto mb-0" style={{ maxWidth: 540 }}>
              Every day, customers use Availync to care for their homes, even when things do not go as planned.
            </p>
          </div>

          <div className="row align-items-center g-4 g-lg-5">
            <div className="col-lg-6">
              <div className="d-flex flex-column gap-3">
                {features.map((f, idx) => {
                  const isActive = activeFeature === idx;
                  return (
                    <button
                      key={f.title}
                      type="button"
                      onClick={() => setActiveFeature(idx)}
                      className="text-start p-3 p-md-4 rounded-4 d-flex align-items-start gap-3"
                      style={{
                        backgroundColor: isActive ? 'var(--av-aubergine-soft)' : '#ffffff',
                        border: isActive
                          ? '1.5px solid var(--av-aubergine)'
                          : '1px solid var(--av-border)',
                        boxShadow: isActive ? 'var(--av-shadow-md)' : 'var(--av-shadow-sm)',
                        transform: isActive ? 'translateX(4px)' : 'none',
                        cursor: 'pointer',
                        transition: 'all 0.2s var(--av-ease)',
                      }}
                    >
                      <span
                        className="d-inline-flex align-items-center justify-content-center rounded-3 flex-shrink-0"
                        style={{
                          width: 38,
                          height: 38,
                          backgroundColor: isActive ? 'var(--av-aubergine)' : 'var(--av-cream-alt)',
                          color: isActive ? '#ffffff' : 'var(--av-aubergine)',
                          fontWeight: 700,
                          fontSize: '0.84rem',
                        }}
                      >
                        0{idx + 1}
                      </span>
                      <div>
                        <div className="fw-bold mb-1" style={{ color: 'var(--av-dark)', fontSize: '1rem' }}>
                          {f.title}
                        </div>
                        <div className="small text-muted" style={{ lineHeight: 1.5 }}>{f.desc}</div>
                      </div>
                    </button>
                  );
                })}
              </div>
            </div>

            <div className="col-lg-6 d-flex justify-content-center">
              <div
                className="w-100 rounded-4 overflow-hidden bg-white"
                style={{
                  maxWidth: 470,
                  border: '1px solid var(--av-border-strong)',
                  boxShadow: 'var(--av-shadow-lg)',
                }}
              >
                <div className="av-card-wavy p-4 text-white" style={{ borderRadius: 0 }}>
                  <div className="d-flex align-items-center justify-content-between mb-2">
                    <span
                      className="px-3 py-1 rounded-pill fw-semibold"
                      style={{
                        backgroundColor: 'rgba(91, 187, 123, 0.22)',
                        color: '#A7F3C3',
                        fontSize: '0.74rem',
                      }}
                    >
                      {features[activeFeature].previewTag}
                    </span>
                    <span className="small" style={{ color: 'rgba(255,255,255,0.75)' }}>
                      0{activeFeature + 1} / 03
                    </span>
                  </div>
                  <div className="av-serif-heading h4 mb-1 text-white">
                    {features[activeFeature].cardTitle}
                  </div>
                  <div className="small" style={{ color: 'rgba(255,255,255,0.84)' }}>
                    {features[activeFeature].previewHeadline}
                  </div>
                </div>

                <div style={{ height: 140, overflow: 'hidden' }}>
                  <img
                    src={features[activeFeature].previewImage}
                    alt={features[activeFeature].cardTitle}
                    style={{ width: '100%', height: '100%', objectFit: 'cover' }}
                  />
                </div>

                <div className="p-4 text-start">
                  <div className="d-flex flex-wrap gap-2 mb-3">
                    {features[activeFeature].previewChips.map((chip) => (
                      <span
                        key={chip}
                        className="px-3 py-1 rounded-pill small fw-semibold"
                        style={{
                          backgroundColor: 'var(--av-aubergine-soft)',
                          color: 'var(--av-aubergine)',
                          fontSize: '0.78rem',
                        }}
                      >
                        ✓ {chip}
                      </span>
                    ))}
                  </div>
                  <p className="small text-muted mb-3" style={{ lineHeight: 1.55 }}>
                    {features[activeFeature].desc}
                  </p>
                  <div className="d-flex flex-wrap align-items-center justify-content-between gap-2 pt-3 border-top" style={{ borderColor: 'var(--av-border)' }}>
                    <span className="small fw-semibold" style={{ color: 'var(--av-aubergine)' }}>
                      {features[activeFeature].previewMetric}
                    </span>
                    <Link to="/search" className="av-btn av-btn-aubergine av-btn-press btn-sm px-3">
                      Try it now &rarr;
                    </Link>
                  </div>
                </div>
              </div>
            </div>
          </div>
        </div>
      </section>

      {/* Popular Service Categories with Real Photos */}
      <section className="py-5" style={{ backgroundColor: 'var(--av-cream-alt)' }}>
        <div className="container py-3">
          <div className="d-flex flex-wrap align-items-end justify-content-between gap-3 mb-4">
            <div>
              <span className="text-uppercase fw-bold small" style={{ color: 'var(--av-coral)', letterSpacing: '0.08em' }}>
                POPULAR SERVICES
              </span>
              <h2 className="av-serif-heading h2 mt-1 mb-1" style={{ color: 'var(--av-dark)' }}>
                Browse what Pakistan books most
              </h2>
              <p className="text-muted small mb-0">
                Pick a category to filter by your city, area, and PKR budget.
              </p>
            </div>
            <Link to="/explore" className="av-btn av-btn-outline av-btn-press btn-sm px-3">
              Explore all categories &rarr;
            </Link>
          </div>

          <div className="row g-3">
            {(categories.length > 0 ? categories.slice(0, 8) : []).map((cat) => (
              <div key={cat.id} className="col-6 col-md-4 col-lg-3">
                <button
                  type="button"
                  onClick={() => openRefineOrSearch(cat.name)}
                  className="av-card av-hover-card overflow-hidden p-0 w-100 h-100 text-start d-flex flex-column border bg-white"
                  style={{ borderColor: 'var(--av-border)', cursor: 'pointer' }}
                >
                  <div className="position-relative w-100" style={{ height: 135 }}>
                    <img
                      src={getCategoryImage(cat.name)}
                      alt={cat.name}
                      style={{ width: '100%', height: '100%', objectFit: 'cover' }}
                    />
                    <div
                      style={{
                        position: 'absolute',
                        inset: 0,
                        background: 'linear-gradient(180deg, rgba(19,46,38,0) 45%, rgba(19,46,38,0.55) 100%)',
                      }}
                    />
                    <span
                      className="position-absolute bottom-0 start-0 m-2 badge rounded-pill px-2 py-1"
                      style={{
                        backgroundColor: 'rgba(255,255,255,0.92)',
                        color: 'var(--av-aubergine)',
                        fontSize: '0.68rem',
                      }}
                    >
                      Verified pros
                    </span>
                  </div>
                  <div className="p-3 d-flex align-items-center justify-content-between gap-2 w-100">
                    <div>
                      <div className="fw-bold text-dark" style={{ fontSize: '0.95rem' }}>
                        {cat.name}
                      </div>
                      <div className="small text-muted" style={{ fontSize: '0.76rem' }}>
                        View ranked pros
                      </div>
                    </div>
                    <span className="fw-bold" style={{ color: 'var(--av-aubergine)' }}>&rarr;</span>
                  </div>
                </button>
              </div>
            ))}
          </div>
        </div>
      </section>

      {/* Visual Trust & Safety Guarantees */}
      <section className="py-5 bg-white">
        <div className="container py-3">
          <div className="row align-items-center g-4 g-lg-5">
            <div className="col-lg-6">
              <div className="position-relative rounded-4 overflow-hidden" style={{ boxShadow: 'var(--av-shadow-lg)' }}>
                <img
                  src="/images/explore/banner.jpg"
                  alt="Verified home service professionals in Pakistan"
                  style={{ width: '100%', height: 380, objectFit: 'cover' }}
                />
                <div
                  className="position-absolute bottom-0 start-0 end-0 p-4 text-white"
                  style={{ background: 'linear-gradient(180deg, rgba(19,46,38,0) 0%, rgba(19,46,38,0.92) 100%)' }}
                >
                  <div className="small fw-semibold" style={{ color: '#A7E8BE' }}>
                    800+ PROFILES ACROSS PAKISTAN
                  </div>
                  <div className="h5 fw-bold mb-0">
                    Real availability, real distances, and honest PKR quotes.
                  </div>
                </div>
              </div>
            </div>

            <div className="col-lg-6">
              <span className="text-uppercase fw-bold small" style={{ color: 'var(--av-coral)', letterSpacing: '0.08em' }}>
                BUILT FOR TRUST
              </span>
              <h2 className="av-serif-heading h2 mt-1 mb-3" style={{ color: 'var(--av-dark)' }}>
                Why homeowners and offices choose Availync
              </h2>
              <div className="row g-3">
                {[
                  {
                    title: 'Zero spam calls',
                    desc: 'Your contact stays private—coordinate directly inside Availync chat only with pros you pick.',
                  },
                  {
                    title: 'Verified job reviews',
                    desc: 'Reviews can only be submitted after a completed Availync booking, never fake listings.',
                  },
                  {
                    title: 'Exact PKR transparency',
                    desc: 'See starting rates and within-budget badges before you even send an estimate request.',
                  },
                  {
                    title: 'Live OSRM routing',
                    desc: 'Pros get accurate arrival directions to your area pin so appointments start on time.',
                  },
                ].map((item) => (
                  <div key={item.title} className="col-sm-6">
                    <div className="p-3 rounded-3 h-100" style={{ backgroundColor: 'var(--av-cream-alt)', border: '1px solid var(--av-border)' }}>
                      <div className="fw-bold small mb-1" style={{ color: 'var(--av-aubergine)' }}>
                        ✓ {item.title}
                      </div>
                      <p className="small text-muted mb-0" style={{ fontSize: '0.82rem', lineHeight: 1.5 }}>
                        {item.desc}
                      </p>
                    </div>
                  </div>
                ))}
              </div>
            </div>
          </div>
        </div>
      </section>

      {/* How It Works */}
      <section className="py-5" style={{ backgroundColor: 'var(--av-cream-alt)' }}>
        <div className="container py-2">
          <div className="text-center mb-5">
            <span className="text-uppercase fw-bold small" style={{ color: 'var(--av-coral)', letterSpacing: '0.08em' }}>
              HOW IT WORKS
            </span>
            <h2 className="av-serif-heading h2 mt-1 mb-2" style={{ color: 'var(--av-dark)' }}>
              From problem to hired pro in 3 steps
            </h2>
            <p className="text-muted small mx-auto mb-0" style={{ maxWidth: 520 }}>
              No endless phone calls or guesswork—compare ranked professionals with clear pricing upfront.
            </p>
          </div>

          <div className="row g-4">
            {[
              {
                num: '01',
                title: 'Search or describe your job',
                desc: 'Pick a service category, set your city/area or map pin, and add your PKR budget and preferred time.',
              },
              {
                num: '02',
                title: 'Compare transparent matches',
                desc: 'See ranked local pros with exact distance, completed jobs, ratings, and why each match fits.',
              },
              {
                num: '03',
                title: 'Negotiate, book & track',
                desc: 'Request estimates, agree on an offer, coordinate in live chat, and review once the job is done.',
              },
            ].map((step) => (
              <div key={step.num} className="col-md-4">
                <div className="av-card p-4 h-100 d-flex flex-column bg-white">
                  <span
                    className="av-tag av-tag-aubergine align-self-start mb-3 fw-bold"
                    style={{ fontSize: '0.78rem' }}
                  >
                    Step {step.num}
                  </span>
                  <h3 className="h5 fw-bold mb-2" style={{ color: 'var(--av-dark)' }}>
                    {step.title}
                  </h3>
                  <p className="small text-muted mb-0" style={{ lineHeight: 1.6 }}>
                    {step.desc}
                  </p>
                </div>
              </div>
            ))}
          </div>
        </div>
      </section>

      {/* Home & Project Guides with Photos */}
      <section className="py-5 bg-white">
        <div className="container py-2">
          <div className="d-flex flex-wrap align-items-end justify-content-between gap-3 mb-4">
            <div>
              <span className="text-uppercase fw-bold small" style={{ color: 'var(--av-coral)', letterSpacing: '0.08em' }}>
                PLANNING GUIDES
              </span>
              <h2 className="av-serif-heading h2 mt-1 mb-1" style={{ color: 'var(--av-dark)' }}>
                Smart checklists before you book
              </h2>
            </div>
            <Link to="/explore" className="small fw-semibold text-decoration-none" style={{ color: 'var(--av-aubergine)' }}>
              View all guides &rarr;
            </Link>
          </div>

          <div className="row g-4">
            {[
              {
                img: '/images/explore/cost-guides.jpg',
                tag: 'PKR Cost Guide',
                title: 'Typical home repair & electrical rates across Pakistan',
                desc: 'Know what to expect for breaker upgrades, UPS wiring, and split AC servicing before you request quotes.',
                to: '/request/new',
              },
              {
                img: '/images/explore/maintenance-tips.jpg',
                tag: 'Seasonal Prep',
                title: 'Summer AC & backup power maintenance checklist',
                desc: 'Keep cooling efficiency high and prevent voltage-surge damage with timely seasonal inspections.',
                to: '/search?q=AC',
              },
              {
                img: '/images/explore/project-guides.jpg',
                tag: 'Renovation',
                title: 'Coordinating electricians, plumbers & painters together',
                desc: 'How to sequence multi-trade work smoothly using Availync Team Builder without budget overruns.',
                to: '/team-builder',
              },
            ].map((guide) => (
              <div key={guide.title} className="col-md-4">
                <Link to={guide.to} className="av-card av-hover-card overflow-hidden h-100 d-flex flex-column text-decoration-none bg-white">
                  <img
                    src={guide.img}
                    alt={guide.title}
                    style={{ width: '100%', height: 180, objectFit: 'cover' }}
                  />
                  <div className="p-4 d-flex flex-column flex-grow-1">
                    <span className="av-tag av-tag-aubergine align-self-start mb-2" style={{ fontSize: '0.72rem' }}>
                      {guide.tag}
                    </span>
                    <h3 className="h6 fw-bold mb-2" style={{ color: 'var(--av-dark)', lineHeight: 1.4 }}>
                      {guide.title}
                    </h3>
                    <p className="small text-muted mb-0 mt-auto" style={{ lineHeight: 1.55 }}>
                      {guide.desc}
                    </p>
                  </div>
                </Link>
              </div>
            ))}
          </div>
        </div>
      </section>

      {/* Team Builder Wavy Spotlight */}
      <section className="py-4 bg-white">
        <div className="container">
          <div className="av-card-wavy p-4 p-md-5 d-flex flex-column flex-lg-row align-items-lg-center justify-content-between gap-4">
            <div style={{ maxWidth: 600 }}>
              <span
                className="badge rounded-pill px-3 py-1 mb-3 fw-semibold"
                style={{
                  backgroundColor: 'rgba(91, 187, 123, 0.2)',
                  color: '#A7E8BE',
                  border: '1px solid rgba(91, 187, 123, 0.35)',
                  fontSize: '0.74rem',
                }}
              >
                MULTI-SERVICE PROJECTS
              </span>
              <h2 className="av-serif-heading h2 text-white mb-2">
                Need an Electrician, Plumber, and AC Tech together?
              </h2>
              <p className="mb-0" style={{ color: 'rgba(255,255,255,0.82)', fontSize: '0.96rem' }}>
                Use Availync&apos;s Team Builder to assemble a coordinated crew for renovations, move-ins, or office setups within one combined PKR budget.
              </p>
            </div>
            <div className="flex-shrink-0">
              <Link to="/team-builder" className="av-btn av-btn-white av-btn-press px-4">
                Try Team Builder &rarr;
              </Link>
            </div>
          </div>
        </div>
      </section>

      {/* Testimonials & Cities Covered */}
      <section className="py-5" style={{ backgroundColor: 'var(--av-cream-alt)' }}>
        <div className="container py-2">
          <div className="text-center mb-4">
            <span className="text-uppercase fw-bold small" style={{ color: 'var(--av-coral)', letterSpacing: '0.08em' }}>
              TRUSTED ACROSS PAKISTAN
            </span>
            <h2 className="av-serif-heading h2 mt-1 mb-3" style={{ color: 'var(--av-dark)' }}>
              Real reviews from verified bookings
            </h2>
            <div className="d-flex flex-wrap justify-content-center gap-2 mb-4">
              {['Lahore', 'Karachi', 'Islamabad', 'Rawalpindi', 'Faisalabad', 'Multan', 'Peshawar'].map((city) => (
                <Link
                  key={city}
                  to={`/search?city=${encodeURIComponent(city)}`}
                  className="av-tag bg-white border text-dark text-decoration-none px-3 py-1"
                  style={{ borderColor: 'var(--av-border)' }}
                >
                  {city}
                </Link>
              ))}
            </div>
          </div>

          <div className="row g-3">
            {[
              {
                name: 'Tariq Mahmood',
                city: 'Gulberg, Lahore',
                service: 'Electrical & UPS Wiring',
                quote: 'Seeing the exact distance, completed jobs, and PKR quote before messaging saved me hours of back-and-forth.',
              },
              {
                name: 'Ayesha Siddiqui',
                city: 'F-10, Islamabad',
                service: 'Inverter AC Service',
                quote: 'Booked an AC technician in 3 minutes for the same evening. Clean work, fair price, and zero spam calls.',
              },
              {
                name: 'Hamza Qureshi',
                city: 'Clifton, Karachi',
                service: 'Plumbing & Tank Repair',
                quote: 'Used the guided request flow and got two clear offers within 15 minutes. Everything stayed organized in one dashboard.',
              },
            ].map((t) => (
              <div key={t.name} className="col-md-4">
                <div className="av-card p-4 h-100 d-flex flex-column justify-content-between bg-white">
                  <div>
                    <div className="d-flex align-items-center justify-content-between mb-2">
                      <span className="small fw-bold" style={{ color: 'var(--av-amber)' }}>
                        ★★★★★ 5.0
                      </span>
                      <span className="av-tag av-tag-aubergine" style={{ fontSize: '0.7rem' }}>
                        {t.service}
                      </span>
                    </div>
                    <p className="small text-dark mb-3" style={{ lineHeight: 1.6 }}>
                      &ldquo;{t.quote}&rdquo;
                    </p>
                  </div>
                  <div className="pt-2 border-top small" style={{ borderColor: 'var(--av-border)' }}>
                    <strong className="text-dark">{t.name}</strong>
                    <span className="text-muted"> &middot; {t.city}</span>
                  </div>
                </div>
              </div>
            ))}
          </div>
        </div>
      </section>

      {/* Interactive FAQ Accordion */}
      <section className="py-5 bg-white">
        <div className="container py-2" style={{ maxWidth: 820 }}>
          <div className="text-center mb-4">
            <span className="text-uppercase fw-bold small" style={{ color: 'var(--av-coral)', letterSpacing: '0.08em' }}>
              FAQ
            </span>
            <h2 className="av-serif-heading h2 mt-1 mb-2" style={{ color: 'var(--av-dark)' }}>
              Frequently asked questions
            </h2>
          </div>

          <div className="d-flex flex-column gap-2">
            {FAQS.map((item, idx) => {
              const isOpen = openFaq === idx;
              return (
                <div
                  key={item.q}
                  className="av-card overflow-hidden"
                  style={{ borderColor: isOpen ? 'var(--av-aubergine)' : 'var(--av-border)' }}
                >
                  <button
                    type="button"
                    onClick={() => setOpenFaq(isOpen ? -1 : idx)}
                    aria-expanded={isOpen}
                    className="w-100 text-start border-0 bg-white p-3 p-md-4 d-flex align-items-center justify-content-between gap-3"
                    style={{ cursor: 'pointer' }}
                  >
                    <span className="fw-bold" style={{ color: 'var(--av-dark)', fontSize: '0.96rem' }}>
                      {item.q}
                    </span>
                    <span
                      className="fw-bold flex-shrink-0"
                      style={{ color: 'var(--av-aubergine)', fontSize: '1.15rem', lineHeight: 1 }}
                    >
                      {isOpen ? '−' : '+'}
                    </span>
                  </button>
                  {isOpen && (
                    <div className="px-3 px-md-4 pb-4 small text-muted" style={{ lineHeight: 1.6 }}>
                      {item.a}
                    </div>
                  )}
                </div>
              );
            })}
          </div>
        </div>
      </section>

      {/* Final Dual CTA */}
      <section className="py-5" style={{ backgroundColor: 'var(--av-cream-alt)' }}>
        <div className="container">
          <div className="row g-3">
            <div className="col-md-6">
              <div className="av-card p-4 p-md-5 h-100 d-flex flex-column justify-content-between" style={{ backgroundColor: 'var(--av-aubergine-soft)', borderColor: 'var(--av-border-strong)' }}>
                <div>
                  <h2 className="av-serif-heading h3 mb-2" style={{ color: 'var(--av-dark)' }}>
                    Ready to get the job done?
                  </h2>
                  <p className="small text-muted mb-4">
                    Answer 3 quick questions and compare verified local pros in your neighborhood.
                  </p>
                </div>
                <div>
                  <Link to="/request/new" className="av-btn av-btn-aubergine av-btn-press px-4">
                    Start a service request &rarr;
                  </Link>
                </div>
              </div>
            </div>
            <div className="col-md-6">
              <div className="av-card p-4 p-md-5 h-100 d-flex flex-column justify-content-between bg-white">
                <div>
                  <h2 className="av-serif-heading h3 mb-2" style={{ color: 'var(--av-dark)' }}>
                    Are you a skilled professional?
                  </h2>
                  <p className="small text-muted mb-4">
                    Set your service radius, weekly hours, and starting PKR rates—get matched with real local jobs.
                  </p>
                </div>
                <div>
                  <Link to="/provider/onboarding" className="av-btn av-btn-outline av-btn-press px-4">
                    Join as a pro &rarr;
                  </Link>
                </div>
              </div>
            </div>
          </div>
        </div>
      </section>

      <SearchRefinementModal
        isOpen={Boolean(refineCategory)}
        category={refineCategory}
        onClose={() => setRefineCategory(null)}
        onChangeSearch={() => setRefineCategory(null)}
        onComplete={(skillIds) => {
          const params = new URLSearchParams({ categoryId: String(refineCategory.id) });
          if (skillIds.length > 0) params.set('skills', skillIds.join(','));
          setRefineCategory(null);
          navigate(`/search?${params.toString()}`);
        }}
      />
    </div>
  );
}
