import { useCallback, useEffect, useState } from 'react';
import { EmptyState, ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { catalogueApi } from '../services/catalogueApi.js';
import { providersApi } from '../services/providersApi.js';
import { formatPkr } from '../utils/formatters.js';

export function ProviderListingsPage() {
  const [listings, setListings] = useState([]);
  const [categories, setCategories] = useState([]);
  const [skills, setSkills] = useState([]);
  const [categoryId, setCategoryId] = useState('');
  const [selectedSkillIds, setSelectedSkillIds] = useState([]);
  const [title, setTitle] = useState('');
  const [basePrice, setBasePrice] = useState('');
  const [description, setDescription] = useState('');
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const [list, cats] = await Promise.all([
        providersApi.getMyListings(),
        catalogueApi.getCategories(),
      ]);
      setListings(Array.isArray(list) ? list : []);
      const catArr = Array.isArray(cats) ? cats : [];
      setCategories(catArr);
      setCategoryId((prev) => prev || (catArr[0]?.id ? String(catArr[0].id) : ''));
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    const id = setTimeout(() => {
      load();
    }, 0);
    return () => clearTimeout(id);
  }, [load]);

  useEffect(() => {
    if (!categoryId) return;
    catalogueApi
      .getCategorySkills(categoryId)
      .then((d) => setSkills(Array.isArray(d) ? d : []))
      .catch(() => setSkills([]));
  }, [categoryId]);

  const handleCreate = async (e) => {
    e.preventDefault();
    setError(null);
    if (!categoryId) {
      setError('Please select a service category.');
      return;
    }
    if (!title.trim()) {
      setError('Listing title is required.');
      return;
    }
    try {
      await providersApi.createListing({
        categoryId: Number(categoryId),
        title: title.trim(),
        description: description.trim() || null,
        priceModel: basePrice ? 'Fixed' : 'Quote',
        priceAmount: basePrice ? Number(basePrice) : null,
        isActive: true,
        skillIds: selectedSkillIds,
      });
      setTitle('');
      setBasePrice('');
      setDescription('');
      setSelectedSkillIds([]);
      await load();
    } catch (err) {
      setError(err);
    }
  };

  const handleDelete = async (id) => {
    setError(null);
    try {
      await providersApi.deleteListing(id);
      await load();
    } catch (err) {
      setError(err);
    }
  };

  return (
    <div className="av-page-enter">
      <h1 className="av-serif-heading h2 mb-1" style={{ color: 'var(--av-dark)' }}>Service listings</h1>
      <p className="text-muted small mb-4">Manage the categories, skills, and starting prices you offer.</p>

      <ErrorBanner error={error} onRetry={load} />

      <div className="av-card p-4 mb-4">
        <h2 className="h6 fw-bold mb-3">Add service listing</h2>
        <form onSubmit={handleCreate} className="d-flex flex-column gap-3">
          <div className="row g-3">
            <div className="col-md-6">
              <select
                className="av-select av-input-pill"
                value={categoryId}
                onChange={(e) => {
                  setCategoryId(e.target.value);
                  setSelectedSkillIds([]);
                }}
              >
                {categories.map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))}
              </select>
            </div>
            <div className="col-md-6">
              <input
                type="number"
                min="0"
                className="av-input av-input-pill"
                placeholder="Base price in PKR (optional)"
                value={basePrice}
                onChange={(e) => setBasePrice(e.target.value)}
              />
            </div>
          </div>

          <div className="d-flex flex-wrap gap-2">
            {skills.map((s) => {
              const checked = selectedSkillIds.includes(s.id);
              return (
                <button
                  key={s.id}
                  type="button"
                  onClick={() =>
                    setSelectedSkillIds((prev) =>
                      prev.includes(s.id) ? prev.filter((x) => x !== s.id) : [...prev, s.id]
                    )
                  }
                  className={`av-tag border ${checked ? 'av-tag-aubergine' : 'bg-white text-dark'}`}
                  style={{ cursor: 'pointer' }}
                >
                  {s.name}
                </button>
              );
            })}
          </div>

          <input
            type="text"
            className="av-input av-input-pill"
            placeholder="Listing title (e.g. Master Electrician Service)"
            value={title}
            onChange={(e) => setTitle(e.target.value)}
            required
          />

          <input
            type="text"
            className="av-input av-input-pill"
            placeholder="Listing description (optional)"
            value={description}
            onChange={(e) => setDescription(e.target.value)}
          />

          <button type="submit" className="av-btn av-btn-aubergine av-btn-press align-self-start">
            Create listing
          </button>
        </form>
      </div>

      {loading ? (
        <LoadingState message="Loading listings..." />
      ) : listings.length === 0 ? (
        <EmptyState title="No listings yet" description="Create your first service listing above." />
      ) : (
        <div className="d-flex flex-column gap-3">
          {listings.map((l) => {
            const lid = l.providerServiceId || l.id;
            return (
              <div key={lid} className="av-card p-4 d-flex justify-content-between align-items-center gap-3">
                <div>
                  <div className="fw-bold">{l.title || l.categoryName || `Category #${l.categoryId}`}</div>
                  <div className="small text-muted">
                    {l.categoryName ? `${l.categoryName} · ` : ''}
                    {(l.priceAmount ?? l.basePrice) != null ? formatPkr(l.priceAmount ?? l.basePrice) : 'Quote required'}
                    {l.description ? ` · ${l.description}` : ''}
                  </div>
                </div>
                <button
                  type="button"
                  onClick={() => handleDelete(lid)}
                  className="av-btn av-btn-outline btn-sm text-danger"
                >
                  Delete
                </button>
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
}

export function ProviderPortfolioPage() {
  const [items, setItems] = useState([]);
  const [title, setTitle] = useState('');
  const [description, setDescription] = useState('');
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const list = await providersApi.getMyPortfolio();
      setItems(Array.isArray(list) ? list : []);
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    const id = setTimeout(() => {
      load();
    }, 0);
    return () => clearTimeout(id);
  }, [load]);

  const handleCreate = async (e) => {
    e.preventDefault();
    setError(null);
    try {
      await providersApi.createPortfolioItem({
        title: title.trim(),
        description: description.trim() || null,
        imageUrl: null,
      });
      setTitle('');
      setDescription('');
      await load();
    } catch (err) {
      setError(err);
    }
  };

  const handleDelete = async (id) => {
    setError(null);
    try {
      await providersApi.deletePortfolioItem(id);
      await load();
    } catch (err) {
      setError(err);
    }
  };

  return (
    <div className="av-page-enter">
      <h1 className="av-serif-heading h2 mb-1" style={{ color: 'var(--av-dark)' }}>Portfolio</h1>
      <p className="text-muted small mb-4">Showcase past work. Items are marked as provider-submitted.</p>

      <ErrorBanner error={error} onRetry={load} />

      <div className="av-card p-4 mb-4">
        <form onSubmit={handleCreate} className="d-flex flex-column gap-3">
          <input
            type="text"
            required
            className="av-input av-input-pill"
            placeholder="Project title (e.g. Inverter AC installation in F-10)"
            value={title}
            onChange={(e) => setTitle(e.target.value)}
          />
          <textarea
            rows={2}
            className="av-textarea"
            placeholder="Brief description of the work completed..."
            value={description}
            onChange={(e) => setDescription(e.target.value)}
          />
          <button type="submit" className="av-btn av-btn-aubergine av-btn-press align-self-start">
            Add portfolio item
          </button>
        </form>
      </div>

      {loading ? (
        <LoadingState message="Loading portfolio..." />
      ) : items.length === 0 ? (
        <EmptyState title="No portfolio items" description="Add examples of your past work above." />
      ) : (
        <div className="row g-3">
          {items.map((item) => {
            const pid = item.portfolioItemId || item.id;
            return (
              <div key={pid} className="col-md-6">
                <div className="av-card p-4 h-100 d-flex justify-content-between align-items-start gap-2">
                  <div>
                    <div className="fw-bold">{item.title}</div>
                    {item.description && <p className="small text-muted mb-0 mt-1">{item.description}</p>}
                  </div>
                  <button
                    type="button"
                    onClick={() => handleDelete(pid)}
                    className="btn btn-link btn-sm text-danger p-0 text-decoration-none"
                  >
                    Delete
                  </button>
                </div>
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
}
