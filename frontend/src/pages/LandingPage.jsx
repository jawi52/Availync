import { useEffect, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import SearchRefinementModal from '../components/SearchRefinementModal.jsx';
import { ErrorBanner } from '../components/StateBanner.jsx';
import { catalogueApi } from '../services/catalogueApi.js';
import { searchApi } from '../services/searchApi.js';
import { useReveal } from '../utils/useReveal.js';

export default function LandingPage() {
  const navigate = useNavigate();
  const [query, setQuery] = useState('');
  const [suggestions, setSuggestions] = useState([]);
  const [categories, setCategories] = useState([]);
  const [problemText, setProblemText] = useState('');
  const [describeResult, setDescribeResult] = useState(null);
  const [describeLoading, setDescribeLoading] = useState(false);
  const [describeError, setDescribeError] = useState(null);
  const [refineCategory, setRefineCategory] = useState(null);
  const [activeFeature, setActiveFeature] = useState(0);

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
    const target = (catName || query).trim();
    const matched = categories.find(
      (c) => c.name.toLowerCase() === target.toLowerCase() || c.name.toLowerCase().includes(target.toLowerCase())
    );
    if (matched) {
      setRefineCategory(matched);
    } else if (target) {
      navigate(`/search?q=${encodeURIComponent(target)}`);
    } else {
      navigate('/request/new');
    }
  };

  const handleSearchSubmit = (e) => {
    e.preventDefault();
    openRefineOrSearch(query);
  };

  const handleDescribeSubmit = async (e) => {
    e.preventDefault();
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
    },
    {
      title: 'Only see local, trusted pros.',
      desc: 'Results are filtered by your area or coordinates across Pakistan, radius, and real availability.',
      cardTitle: 'Verified availability & distance.',
    },
    {
      title: 'See why a pro is ranked.',
      desc: 'Ratings, completed jobs, distance, and budget fit are shown transparently as reasons.',
      cardTitle: 'Every rank is explained.',
    },
  ];

  return (
    <div className="av-page-enter">
      {/* Hero */}
      <section className="av-hero">
        <div className="container">
          <div className="row align-items-center g-4">
            <div className="col-lg-6">
              <h1 className="av-hero-title mb-3">
                For every job Pakistan needs done.
              </h1>
              <p className="mb-4" style={{ color: 'rgba(255,255,255,0.88)', fontSize: '1.05rem', maxWidth: 460 }}>
                Find local pros for repairs, lessons, and home projects across Pakistan, all in one place.
              </p>

              {/* Search & Describe Card */}
              <div className="av-card p-3 p-md-4 text-dark mb-3" style={{ maxWidth: 480 }}>
                <form onSubmit={handleSearchSubmit}>
                  <label htmlFor="hero-search" className="form-label fw-bold small mb-2">
                    Search for a provider
                  </label>
                  <div className="d-flex gap-2 position-relative">
                    <input
                      id="hero-search"
                      type="text"
                      className="av-input av-input-pill"
                      placeholder="Service or skill, e.g. Electrician, Plumber"
                      value={query}
                      onChange={(e) => setQuery(e.target.value)}
                    />
                    <button type="submit" className="av-btn av-btn-aubergine av-btn-press">
                      Search &rarr;
                    </button>
                  </div>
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

                <div className="d-flex align-items-center gap-2 my-3 text-muted small">
                  <hr className="flex-grow-1 m-0" />
                  <span>OR</span>
                  <hr className="flex-grow-1 m-0" />
                </div>

                <form onSubmit={handleDescribeSubmit}>
                  <label htmlFor="hero-describe" className="form-label fw-bold small mb-2">
                    Describe your problem
                  </label>
                  <textarea
                    id="hero-describe"
                    rows={3}
                    className="av-textarea mb-3"
                    placeholder="e.g. My AC is not cooling. I need someone tomorrow evening, under PKR 3,000."
                    value={problemText}
                    onChange={(e) => setProblemText(e.target.value)}
                  />
                  <button
                    type="submit"
                    disabled={describeLoading}
                    className="av-btn av-btn-coral av-btn-press w-100"
                  >
                    {describeLoading ? 'Matching your problem...' : 'Find a pro →'}
                  </button>
                </form>

                <ErrorBanner error={describeError} />

                {describeResult && (
                  <div className="mt-3 p-3 rounded-3" style={{ backgroundColor: 'var(--av-cream)' }}>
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

              <p className="small mb-2" style={{ color: 'rgba(255,255,255,0.82)', maxWidth: 460 }}>
                Search takes you step by step through location, skills, time and budget. Describing your problem matches categories for you.
              </p>
              <p className="small mb-4" style={{ color: 'rgba(255,255,255,0.75)' }}>
                No calls or texts until you send a request.
              </p>

              <div className="d-flex flex-wrap gap-4 pt-1">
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

            <div className="col-lg-6 d-none d-lg-flex justify-content-end align-items-end">
              <div
                className="p-4 rounded-4 text-center"
                style={{
                  width: 360,
                  height: 360,
                  background: 'rgba(255,255,255,0.08)',
                  border: '1px solid rgba(255,255,255,0.16)',
                  display: 'flex',
                  flexDirection: 'column',
                  justifyContent: 'center',
                  alignItems: 'center',
                }}
              >
                <div className="av-tag av-tag-cream mb-3">Pakistan-wide</div>
                <div className="h4 fw-bold mb-2">Transparent local matching</div>
                <p className="small mb-3" style={{ color: 'rgba(255,255,255,0.8)' }}>
                  Browse active professionals by service category, skills, budget in PKR, and real-time availability.
                </p>
                <Link to="/explore" className="av-btn av-btn-white av-btn-press">
                  Explore categories &rarr;
                </Link>
              </div>
            </div>
          </div>
        </div>
      </section>

      {/* Value Proposition Section */}
      <section ref={sectionRef} className={`py-5 ${sectionRevealClass}`}>
        <div className="container py-3">
          <div className="text-center mb-5">
            <h2 className="h2 fw-bold mb-2">
              Pros for every project in <span className="av-underline-coral">Pakistan.</span>
            </h2>
            <p className="text-muted">
              Every day, customers use Availync to care for their homes, even when things do not go as planned.
            </p>
          </div>

          <div className="row align-items-center g-4">
            <div className="col-lg-6">
              <div className="d-flex flex-column gap-3">
                {features.map((f, idx) => (
                  <button
                    key={f.title}
                    type="button"
                    onClick={() => setActiveFeature(idx)}
                    className="text-start p-3 p-md-4 rounded-4 bg-white av-hover-card"
                    style={{
                      border:
                        activeFeature === idx
                          ? '1.5px solid var(--av-coral)'
                          : '1px solid var(--av-border)',
                      cursor: 'pointer',
                    }}
                  >
                    <div className="fw-bold mb-1">{f.title}</div>
                    <div className="small text-muted">{f.desc}</div>
                  </button>
                ))}
              </div>
            </div>

            <div className="col-lg-6 d-flex justify-content-center">
              <div
                className="bg-white d-flex flex-column align-items-center justify-content-center p-4 text-center shadow-sm"
                style={{
                  width: 280,
                  height: 360,
                  borderRadius: 34,
                  border: '6px solid var(--av-dark)',
                }}
              >
                <div className="av-tag av-tag-aubergine mb-3">Availync</div>
                <div className="h5 fw-bold mb-2">{features[activeFeature].cardTitle}</div>
                <p className="small text-muted mb-3">{features[activeFeature].desc}</p>
                <Link to="/search" className="av-btn av-btn-aubergine av-btn-press btn-sm">
                  Start searching
                </Link>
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
