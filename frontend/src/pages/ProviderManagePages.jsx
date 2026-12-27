import { useCallback, useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { EmptyState, ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { catalogueApi } from '../services/catalogueApi.js';
import { providersApi } from '../services/providersApi.js';
import { formatPkr } from '../utils/formatters.js';

export function ProviderListingsPage() {
  const [listings, setListings] = useState([]);
  const [categories, setCategories] = useState([]);
  const [skills, setSkills] = useState([]);
  const [editingId, setEditingId] = useState(null);
  const [categoryId, setCategoryId] = useState('');
  const [selectedSkillIds, setSelectedSkillIds] = useState([]);
  const [title, setTitle] = useState('');
  const [priceModel, setPriceModel] = useState('Fixed');
  const [basePrice, setBasePrice] = useState('');
  const [description, setDescription] = useState('');
  const [loading, setLoading] = useState(true);
  const [skillsLoading, setSkillsLoading] = useState(false);
  const [saving, setSaving] = useState(false);
  const [deletingId, setDeletingId] = useState(null);
  const [error, setError] = useState(null);
  const [onboardingRequired, setOnboardingRequired] = useState(false);
  const [suspended, setSuspended] = useState(false);
  const [successMsg, setSuccessMsg] = useState('');
  const skillRequestRef = useRef(0);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    setOnboardingRequired(false);
    setSuspended(false);
    try {
      const prof = await providersApi.getMyProfile().catch((err) => {
        if (err?.status === 404) return null;
        throw err;
      });
      if (!prof) {
        setOnboardingRequired(true);
        return;
      }
      if (prof.profileStatus === 'Suspended') {
        setSuspended(true);
        return;
      }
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
    const reqId = ++skillRequestRef.current;
    if (!categoryId) return undefined;
    catalogueApi
      .getCategorySkills(categoryId)
      .then((d) => {
        if (skillRequestRef.current !== reqId) return;
        const list = Array.isArray(d) ? d : [];
        setSkills(list);
        const validIds = new Set(list.map((s) => s.id));
        setSelectedSkillIds((prev) => prev.filter((id) => validIds.has(id)));
      })
      .catch((err) => {
        if (skillRequestRef.current !== reqId) return;
        setSkills([]);
        setError(err);
      })
      .finally(() => {
        if (skillRequestRef.current === reqId) setSkillsLoading(false);
      });
    return () => {
      if (skillRequestRef.current === reqId) skillRequestRef.current += 1;
    };
  }, [categoryId]);

  const resetForm = (defaultCatId) => {
    setEditingId(null);
    setTitle('');
    setPriceModel('Fixed');
    setBasePrice('');
    setDescription('');
    setSelectedSkillIds([]);
    if (defaultCatId) setCategoryId(String(defaultCatId));
  };

  const handleEdit = (listing) => {
    const lid = listing.providerServiceId || listing.id;
    setEditingId(lid);
    setCategoryId(String(listing.categoryId));
    setTitle(listing.title || '');
    setPriceModel(listing.priceModel || 'Fixed');
    const amount = listing.priceAmount ?? listing.basePrice;
    setBasePrice(amount != null ? String(amount) : '');
    setDescription(listing.description || '');
    setSelectedSkillIds(Array.isArray(listing.skills) ? listing.skills.map((s) => s.id) : []);
    setSuccessMsg('');
    setError(null);
  };

  const handleSubmit = async (e) => {
    e.preventDefault();
    setError(null);
    setSuccessMsg('');
    if (!categoryId) {
      setError('Please select a service category.');
      return;
    }
    if (!title.trim()) {
      setError('Listing title is required.');
      return;
    }
    if (priceModel !== 'Quote' && (basePrice === '' || Number(basePrice) < 0 || Number.isNaN(Number(basePrice)))) {
      setError('Please enter a valid non-negative price for Fixed, Starting, or Hourly listings.');
      return;
    }

    const payload = {
      categoryId: Number(categoryId),
      title: title.trim(),
      description: description.trim() || null,
      priceModel,
      priceAmount: priceModel === 'Quote' ? null : Number(basePrice),
      isActive: true,
      skillIds: selectedSkillIds,
    };

    setSaving(true);
    try {
      if (editingId) {
        await providersApi.updateListing(editingId, payload);
        setSuccessMsg('Listing updated successfully.');
      } else {
        await providersApi.createListing(payload);
        setSuccessMsg('Listing created successfully.');
      }
      resetForm(categories[0]?.id);
      await load();
    } catch (err) {
      setError(err);
    } finally {
      setSaving(false);
    }
  };

  const handleDelete = async (id) => {
    setError(null);
    setSuccessMsg('');
    setDeletingId(id);
    try {
      await providersApi.deleteListing(id);
      if (editingId === id) resetForm(categories[0]?.id);
      setSuccessMsg('Listing deactivated.');
      await load();
    } catch (err) {
      setError(err);
    } finally {
      setDeletingId(null);
    }
  };

  return (
    <div className="av-page-enter">
      <h1 className="av-serif-heading h2 mb-1" style={{ color: 'var(--av-dark)' }}>Service listings</h1>
      <p className="text-muted small mb-4">Manage the categories, skills, and starting prices you offer.</p>

      <ErrorBanner error={error} onRetry={load} />
      {successMsg && (
        <div className="alert alert-success py-2 small" role="status">
          {successMsg}
        </div>
      )}

      {!loading && onboardingRequired && (
        <EmptyState
          title="Complete your provider profile first"
          description="Set up your base location and service details before creating service listings."
          action={<Link to="/become-a-pro" className="av-btn av-btn-aubergine av-btn-press btn-sm px-4">Start provider setup</Link>}
        />
      )}
      {!loading && suspended && (
        <div className="alert alert-warning small" role="alert">
          Your provider profile is currently suspended and service listings cannot be modified.
        </div>
      )}

      {!onboardingRequired && !suspended && (
      <>
      <div className="av-card p-4 mb-4">
        <div className="d-flex align-items-center justify-content-between mb-3">
          <h2 className="h6 fw-bold mb-0">{editingId ? `Edit listing #${editingId}` : 'Add service listing'}</h2>
          {editingId && (
            <button
              type="button"
              onClick={() => resetForm(categories[0]?.id)}
              className="av-btn av-btn-ghost btn-sm"
            >
              Cancel edit
            </button>
          )}
        </div>
        <form onSubmit={handleSubmit} className="d-flex flex-column gap-3">
          <div className="row g-3">
            <div className="col-md-4">
              <select
                className="av-select av-input-pill"
                aria-label="Service category"
                value={categoryId}
                onChange={(e) => {
                  const next = e.target.value;
                  setSkills([]);
                  setSkillsLoading(Boolean(next));
                  setCategoryId(next);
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
            <div className="col-md-4">
              <select
                className="av-select av-input-pill"
                aria-label="Pricing model"
                value={priceModel}
                onChange={(e) => setPriceModel(e.target.value)}
              >
                <option value="Fixed">Fixed price</option>
                <option value="Starting">Starting from</option>
                <option value="Hourly">Hourly rate</option>
                <option value="Quote">Quote required</option>
              </select>
            </div>
            <div className="col-md-4">
              <input
                type="number"
                min="0"
                disabled={priceModel === 'Quote'}
                className="av-input av-input-pill"
                placeholder={priceModel === 'Quote' ? 'Quote after review' : 'Price in PKR'}
                aria-label="Price in PKR"
                value={priceModel === 'Quote' ? '' : basePrice}
                onChange={(e) => setBasePrice(e.target.value)}
              />
            </div>
          </div>

          <div className="d-flex flex-wrap gap-2">
            {skillsLoading ? (
              <span className="small text-muted" role="status">Loading skills...</span>
            ) : skills.length === 0 ? (
              <span className="small text-muted">No skills available for this category.</span>
            ) : (
              skills.map((s) => {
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
              })
            )}
          </div>

          <input
            type="text"
            maxLength={150}
            className="av-input av-input-pill"
            placeholder="Listing title (e.g. Master Electrician Service)"
            aria-label="Listing title"
            value={title}
            onChange={(e) => setTitle(e.target.value)}
            required
          />

          <input
            type="text"
            maxLength={2000}
            className="av-input av-input-pill"
            placeholder="Listing description (optional)"
            aria-label="Listing description"
            value={description}
            onChange={(e) => setDescription(e.target.value)}
          />

          <button type="submit" disabled={saving} className="av-btn av-btn-aubergine av-btn-press align-self-start">
            {saving ? 'Saving...' : editingId ? 'Save listing changes' : 'Create listing'}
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
            const catName = l.categoryName || categories.find((c) => Number(c.id) === Number(l.categoryId))?.name;
            return (
              <div key={lid} className="av-card p-4 d-flex flex-wrap justify-content-between align-items-center gap-3">
                <div>
                  <div className="d-flex align-items-center gap-2 flex-wrap">
                    <span className="fw-bold">{l.title || catName || `Category #${l.categoryId}`}</span>
                    <span className={`av-tag ${l.isActive === false ? 'av-tag-danger' : 'av-tag-success'}`} style={{ fontSize: '0.7rem' }}>
                      {l.isActive === false ? 'Inactive' : 'Active'}
                    </span>
                  </div>
                  <div className="small text-muted">
                    {catName ? `${catName} · ` : ''}
                    {l.priceModel || 'Fixed'}:{' '}
                    {(l.priceAmount ?? l.basePrice) != null ? formatPkr(l.priceAmount ?? l.basePrice) : 'Quote required'}
                    {l.description ? ` · ${l.description}` : ''}
                  </div>
                  {Array.isArray(l.skills) && l.skills.length > 0 && (
                    <div className="d-flex flex-wrap gap-1 mt-2">
                      {l.skills.map((sk) => (
                        <span key={sk.id} className="av-tag av-tag-cream" style={{ fontSize: '0.7rem' }}>
                          {sk.name}
                        </span>
                      ))}
                    </div>
                  )}
                </div>
                <div className="d-flex gap-2">
                  <button
                    type="button"
                    onClick={() => handleEdit(l)}
                    className="av-btn av-btn-outline btn-sm"
                  >
                    Edit
                  </button>
                  <button
                    type="button"
                    disabled={deletingId === lid}
                    onClick={() => handleDelete(lid)}
                    className="av-btn av-btn-outline btn-sm text-danger"
                  >
                    {deletingId === lid ? 'Removing...' : 'Deactivate'}
                  </button>
                </div>
              </div>
            );
          })}
        </div>
      )}
      </>
      )}
    </div>
  );
}

export function ProviderPortfolioPage() {
  const [items, setItems] = useState([]);
  const [editingId, setEditingId] = useState(null);
  const [title, setTitle] = useState('');
  const [description, setDescription] = useState('');
  const [mediaUrl, setMediaUrl] = useState('');
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [deletingId, setDeletingId] = useState(null);
  const [error, setError] = useState(null);
  const [onboardingRequired, setOnboardingRequired] = useState(false);
  const [suspended, setSuspended] = useState(false);
  const [successMsg, setSuccessMsg] = useState('');

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    setOnboardingRequired(false);
    setSuspended(false);
    try {
      const prof = await providersApi.getMyProfile().catch((err) => {
        if (err?.status === 404) return null;
        throw err;
      });
      if (!prof) {
        setOnboardingRequired(true);
        return;
      }
      if (prof.profileStatus === 'Suspended') {
        setSuspended(true);
        return;
      }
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

  const resetForm = () => {
    setEditingId(null);
    setTitle('');
    setDescription('');
    setMediaUrl('');
  };

  const handleSubmit = async (e) => {
    e.preventDefault();
    setError(null);
    setSuccessMsg('');
    if (!title.trim()) {
      setError('Project title is required.');
      return;
    }
    if (!/^https?:\/\/.+/i.test(mediaUrl.trim())) {
      setError('Please enter a valid HTTP or HTTPS image/media URL.');
      return;
    }

    const payload = {
      title: title.trim(),
      description: description.trim() || null,
      mediaUrl: mediaUrl.trim(),
    };

    setSaving(true);
    try {
      if (editingId) {
        await providersApi.updatePortfolioItem(editingId, payload);
        setSuccessMsg('Portfolio item updated.');
      } else {
        await providersApi.createPortfolioItem(payload);
        setSuccessMsg('Portfolio item added.');
      }
      resetForm();
      await load();
    } catch (err) {
      setError(err);
    } finally {
      setSaving(false);
    }
  };

  const handleDelete = async (id) => {
    setError(null);
    setSuccessMsg('');
    setDeletingId(id);
    try {
      await providersApi.deletePortfolioItem(id);
      if (editingId === id) resetForm();
      setSuccessMsg('Portfolio item deleted.');
      await load();
    } catch (err) {
      setError(err);
    } finally {
      setDeletingId(null);
    }
  };

  return (
    <div className="av-page-enter">
      <h1 className="av-serif-heading h2 mb-1" style={{ color: 'var(--av-dark)' }}>Portfolio</h1>
      <p className="text-muted small mb-4">Showcase past work via HTTP(S) media links. Items are labeled as provider-submitted.</p>

      <ErrorBanner error={error} onRetry={load} />
      {successMsg && (
        <div className="alert alert-success py-2 small" role="status">
          {successMsg}
        </div>
      )}

      {!loading && onboardingRequired && (
        <EmptyState
          title="Complete your provider profile first"
          description="Set up your provider profile before adding portfolio items."
          action={<Link to="/become-a-pro" className="av-btn av-btn-aubergine av-btn-press btn-sm px-4">Start provider setup</Link>}
        />
      )}
      {!loading && suspended && (
        <div className="alert alert-warning small" role="alert">
          Your provider profile is currently suspended and portfolio items cannot be modified.
        </div>
      )}

      {!onboardingRequired && !suspended && (
      <>
      <div className="av-card p-4 mb-4">
        <div className="d-flex align-items-center justify-content-between mb-3">
          <h2 className="h6 fw-bold mb-0">{editingId ? `Edit portfolio item #${editingId}` : 'Add portfolio item'}</h2>
          {editingId && (
            <button type="button" onClick={resetForm} className="av-btn av-btn-ghost btn-sm">
              Cancel edit
            </button>
          )}
        </div>
        <form onSubmit={handleSubmit} className="d-flex flex-column gap-3">
          <input
            type="text"
            required
            maxLength={150}
            className="av-input av-input-pill"
            placeholder="Project title (e.g. Inverter AC installation in F-10)"
            aria-label="Project title"
            value={title}
            onChange={(e) => setTitle(e.target.value)}
          />
          <input
            type="url"
            required
            maxLength={500}
            className="av-input av-input-pill"
            placeholder="Media URL (https://...)"
            aria-label="Media URL"
            value={mediaUrl}
            onChange={(e) => setMediaUrl(e.target.value)}
          />
          <textarea
            rows={2}
            maxLength={2000}
            className="av-textarea"
            placeholder="Brief description of the work completed (optional)..."
            aria-label="Project description"
            value={description}
            onChange={(e) => setDescription(e.target.value)}
          />
          <button type="submit" disabled={saving} className="av-btn av-btn-aubergine av-btn-press align-self-start">
            {saving ? 'Saving...' : editingId ? 'Save changes' : 'Add portfolio item'}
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
                  <div className="min-w-0">
                    <div className="fw-bold">{item.title}</div>
                    {item.description && <p className="small text-muted mb-1 mt-1">{item.description}</p>}
                    {item.mediaUrl && (
                      <a
                        href={item.mediaUrl}
                        target="_blank"
                        rel="noopener noreferrer"
                        className="small text-decoration-underline text-truncate d-block"
                      >
                        {item.mediaUrl}
                      </a>
                    )}
                  </div>
                  <div className="d-flex gap-2 flex-shrink-0">
                    <button
                      type="button"
                      onClick={() => {
                        setEditingId(pid);
                        setTitle(item.title || '');
                        setDescription(item.description || '');
                        setMediaUrl(item.mediaUrl || '');
                      }}
                      className="btn btn-link btn-sm p-0 text-decoration-none"
                    >
                      Edit
                    </button>
                    <button
                      type="button"
                      disabled={deletingId === pid}
                      onClick={() => handleDelete(pid)}
                      className="btn btn-link btn-sm text-danger p-0 text-decoration-none"
                    >
                      {deletingId === pid ? 'Deleting...' : 'Delete'}
                    </button>
                  </div>
                </div>
              </div>
            );
          })}
        </div>
      )}
      </>
      )}
    </div>
  );
}
