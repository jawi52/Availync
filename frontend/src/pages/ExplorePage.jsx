import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { catalogueApi } from '../services/catalogueApi.js';

const TABS = [
  { id: 'home', label: 'Home maintenance' },
  { id: 'remodeling', label: 'Remodeling' },
  { id: 'outdoor', label: 'Outdoor upkeep' },
  { id: 'essential', label: 'Essential services' },
];

const CATEGORY_IMAGES = [
  { match: 'electrician', src: '/images/explore/electrician.jpg' },
  { match: 'plumber', src: '/images/explore/plumber.jpg' },
  { match: 'ac', src: '/images/explore/ac-technician.jpg' },
  { match: 'appliance', src: '/images/explore/ac-technician.jpg' },
  { match: 'carpenter', src: '/images/explore/carpenter.jpg' },
  { match: 'mechanic', src: '/images/explore/mechanic.jpg' },
  { match: 'computer', src: '/images/explore/computer-repair.jpg' },
  { match: 'tutor', src: '/images/explore/tutor.jpg' },
  { match: 'designer', src: '/images/explore/designer.jpg' },
  { match: 'tiler', src: '/images/explore/tiler.jpg' },
  { match: 'painter', src: '/images/explore/painter.jpg' },
];

function getCategoryImage(name = '') {
  const lower = name.toLowerCase();
  const found = CATEGORY_IMAGES.find((item) => lower.includes(item.match));
  return found ? found.src : null;
}

const GUIDE_CARDS = [
  {
    title: 'Cost guides',
    desc: 'Compare PKR rates across providers before sending a request.',
    image: '/images/explore/cost-guides.jpg',
    to: '/search',
    cta: 'Compare rates',
  },
  {
    title: 'Maintenance tips',
    desc: 'Keep your home and appliances in shape year-round.',
    image: '/images/explore/maintenance-tips.jpg',
    to: '/request/new',
    cta: 'Post a request',
  },
  {
    title: 'Project guides',
    desc: 'Know what skills to filter for before hiring a pro.',
    image: '/images/explore/project-guides.jpg',
    to: '/team-builder',
    cta: 'Build a team',
  },
];

const photoCardStyle = (imageSrc) => ({
  minHeight: 205,
  cursor: 'pointer',
  color: '#ffffff',
  borderRadius: 'var(--av-radius-md)',
  boxShadow: 'var(--av-shadow-sm)',
  background: imageSrc
    ? `linear-gradient(180deg, rgba(15, 36, 30, 0.24) 0%, rgba(15, 36, 30, 0.58) 52%, rgba(15, 36, 30, 0.92) 100%), url('${imageSrc}') center / cover no-repeat`
    : 'var(--av-gradient-card)',
});

export default function ExplorePage() {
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

      <div
        className="p-4 p-md-5 mb-4 d-flex flex-column justify-content-end rounded-4 overflow-hidden text-white"
        style={{
          minHeight: 220,
          background:
            "linear-gradient(95deg, rgba(15, 36, 30, 0.88) 0%, rgba(19, 46, 38, 0.64) 58%, rgba(19, 46, 38, 0.38) 100%), url('/images/explore/banner.jpg') center / cover no-repeat",
          boxShadow: 'var(--av-shadow-md)',
        }}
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
          {displayedCategories.map((cat) => {
            const imageSrc = getCategoryImage(cat.name);
            return (
              <div key={cat.id} className="col-12 col-sm-6 col-lg-3">
                <Link
                  to={`/search?categoryId=${cat.id}`}
                  className="av-hover-card av-btn-press w-100 h-100 text-start p-4 d-flex align-items-end text-decoration-none overflow-hidden"
                  style={photoCardStyle(imageSrc)}
                >
                  <div>
                    <div className="fw-bold fs-5">{cat.name}</div>
                    <div className="small" style={{ color: 'rgba(255,255,255,0.85)' }}>
                      View ranked pros &rarr;
                    </div>
                  </div>
                </Link>
              </div>
            );
          })}
        </div>
      )}

      <div className="row g-3 mb-5">
        {GUIDE_CARDS.map((guide) => (
          <div key={guide.title} className="col-md-4">
            <Link
              to={guide.to}
              className="p-4 rounded-4 text-white h-100 d-flex flex-column justify-content-end av-hover-card overflow-hidden text-decoration-none"
              style={{
                minHeight: 195,
                boxShadow: 'var(--av-shadow-sm)',
                background: `linear-gradient(180deg, rgba(15, 36, 30, 0.26) 0%, rgba(15, 36, 30, 0.62) 52%, rgba(15, 36, 30, 0.92) 100%), url('${guide.image}') center / cover no-repeat`,
              }}
            >
              <div className="fw-bold fs-5 mb-1">{guide.title}</div>
              <div className="small mb-2" style={{ color: 'rgba(255,255,255,0.86)' }}>
                {guide.desc}
              </div>
              <span className="small fw-semibold" style={{ color: 'var(--av-coral)' }}>
                {guide.cta} &rarr;
              </span>
            </Link>
          </div>
        ))}
      </div>

      <div
        className="p-4 p-md-5 rounded-4"
        style={{
          backgroundColor: 'var(--av-cream-alt)',
          border: '1px solid var(--av-border)',
        }}
      >
        <div className="row align-items-center g-4">
          <div className="col-lg-7">
            <span className="av-tag av-tag-aubergine mb-2">Custom Projects &amp; Multi-Trade Jobs</span>
            <h2 className="h4 fw-bold mb-2">Need something specific—or a full team?</h2>
            <p className="small text-muted mb-3 mb-lg-0" style={{ maxWidth: 540 }}>
              Post a custom request with your area and PKR budget, or use our Team Builder to coordinate multiple skilled pros for one project.
            </p>
          </div>
          <div className="col-lg-5 d-flex flex-wrap justify-content-lg-end gap-2">
            <Link to="/request/new" className="av-btn av-btn-aubergine av-btn-press">
              Post a request &rarr;
            </Link>
            <Link to="/team-builder" className="av-btn av-btn-outline av-btn-press">
              Build a team
            </Link>
            <Link to="/provider/onboarding" className="av-btn av-btn-ghost av-btn-press">
              Join as a pro
            </Link>
          </div>
        </div>
      </div>
    </div>
  );
}
