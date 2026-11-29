import { useEffect, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { catalogueApi } from '../services/catalogueApi.js';

const TABS = [
  { id: 'home', label: 'Home maintenance' },
  { id: 'remodeling', label: 'Remodeling' },
  { id: 'outdoor', label: 'Outdoor upkeep' },
  { id: 'essential', label: 'Essential services' },
];

export default function ExplorePage() {
  const navigate = useNavigate();
  const [activeTab, setActiveTab] = useState('home');
  const [categories, setCategories] = useState([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(null);

  const loadCategories = () => {
    setLoading(true);
    setError(null);
    catalogueApi
      .getCategories()
      .then((data) => setCategories(Array.isArray(data) ? data : []))
      .catch((err) => setError(err))
      .finally(() => setLoading(false));
  };

  useEffect(() => {
    const id = setTimeout(() => {
      loadCategories();
    }, 0);
    return () => clearTimeout(id);
  }, []);

  const filteredCategories = (() => {
    if (categories.length === 0) return [];
    const lower = (c) => c.name.toLowerCase();
    if (activeTab === 'home') {
      return categories.filter((c) =>
        ['electrician', 'plumber', 'ac', 'appliance', 'repair'].some((k) => lower(c).includes(k))
      );
    }
    if (activeTab === 'remodeling') {
      return categories.filter((c) =>
        ['carpenter', 'painter', 'tiler', 'designer'].some((k) => lower(c).includes(k))
      );
    }
    if (activeTab === 'outdoor') {
      return categories.filter((c) =>
        ['mechanic', 'painter', 'plumber', 'electrician'].some((k) => lower(c).includes(k))
      );
    }
    return categories;
  })();

  const displayedCategories = filteredCategories.length > 0 ? filteredCategories : categories;

  return (
    <div className="container py-5 av-page-enter">
      <div className="text-center mb-4">
        <h1 className="h2 fw-bold mb-3">Explore more projects.</h1>

        <div className="d-flex justify-content-center flex-wrap gap-4 border-bottom pb-2" style={{ borderColor: 'var(--av-border)' }}>
          {TABS.map((tab) => (
            <button
              key={tab.id}
              type="button"
              onClick={() => setActiveTab(tab.id)}
              className={`av-tab-link ${activeTab === tab.id ? 'active' : ''}`}
            >
              {tab.label}
            </button>
          ))}
        </div>
      </div>

      {/* Featured Gradient Banner */}
      <div
        className="av-card-gradient p-4 p-md-5 mb-4 d-flex flex-column justify-content-end"
        style={{ minHeight: 200 }}
      >
        <div className="d-flex flex-column flex-md-row align-items-md-end justify-content-between gap-3">
          <div>
            <h2 className="h4 fw-bold mb-1">
              These annoying chores used to eat up your whole weekend. Not anymore.
            </h2>
            <p className="mb-0 small" style={{ color: 'rgba(255,255,255,0.85)' }}>
              Pick a service category to view available professionals near your location in Pakistan.
            </p>
          </div>
          <Link to="/search" className="av-btn av-btn-white av-btn-press">
            Browse all pros &rarr;
          </Link>
        </div>
      </div>

      {loading && <LoadingState message="Loading service categories..." />}
      <ErrorBanner error={error} onRetry={loadCategories} />

      {!loading && !error && (
        <div className="row g-3 mb-5">
          {displayedCategories.map((cat) => (
            <div key={cat.id} className="col-12 col-sm-6 col-lg-3">
              <button
                type="button"
                onClick={() => navigate(`/search?categoryId=${cat.id}`)}
                className="av-card-gradient av-hover-card av-btn-press w-100 h-100 text-start p-4 d-flex align-items-end"
                style={{ minHeight: 150, cursor: 'pointer' }}
              >
                <div>
                  <div className="fw-bold fs-5">{cat.name}</div>
                  <div className="small" style={{ color: 'rgba(255,255,255,0.8)' }}>
                    View ranked pros &rarr;
                  </div>
                </div>
              </button>
            </div>
          ))}
        </div>
      )}

      {/* Guide Cards matching PDF Page 2 */}
      <div className="row g-3">
        <div className="col-md-4">
          <div
            className="p-4 rounded-4 text-white h-100 d-flex flex-column justify-content-end av-hover-card"
            style={{ backgroundColor: 'var(--av-aubergine)', minHeight: 150 }}
          >
            <div className="fw-bold">Cost guides</div>
            <div className="small" style={{ color: 'rgba(255,255,255,0.8)' }}>
              Compare PKR rates across providers before sending a request.
            </div>
          </div>
        </div>
        <div className="col-md-4">
          <div
            className="p-4 rounded-4 text-white h-100 d-flex flex-column justify-content-end av-hover-card"
            style={{ backgroundColor: 'var(--av-dark-card)', minHeight: 150 }}
          >
            <div className="fw-bold">Maintenance tips</div>
            <div className="small" style={{ color: 'rgba(255,255,255,0.8)' }}>
              Keep your home and appliances in shape year-round.
            </div>
          </div>
        </div>
        <div className="col-md-4">
          <div
            className="p-4 rounded-4 text-white h-100 d-flex flex-column justify-content-end av-hover-card"
            style={{ background: 'var(--av-gradient-coral-card)', minHeight: 150 }}
          >
            <div className="fw-bold">Project guides</div>
            <div className="small" style={{ color: 'rgba(255,255,255,0.9)' }}>
              Know what skills to filter for before hiring a pro.
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
