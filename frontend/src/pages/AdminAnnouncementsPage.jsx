import { useCallback, useEffect, useState } from 'react';
import { EmptyState, ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { announcementsApi } from '../services/announcementsApi.js';
import { formatDateTimePkt } from '../utils/formatters.js';

const EMPTY_FORM = {
  title: '',
  message: '',
  category: 'General',
  priority: 'Normal',
  targetAudience: 'All',
  targetCity: '',
};

export default function AdminAnnouncementsPage() {
  const [announcements, setAnnouncements] = useState([]);
  const [auditLogs, setAuditLogs] = useState([]);
  const [form, setForm] = useState(EMPTY_FORM);
  const [editingId, setEditingId] = useState(null);
  const [previewOpen, setPreviewOpen] = useState(false);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState(null);
  const [statusMsg, setStatusMsg] = useState(null);

  const loadAll = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const [annRes, auditRes] = await Promise.all([
        announcementsApi.getAll(1, 30),
        announcementsApi.getAuditLogs(1, 20),
      ]);
      setAnnouncements(annRes?.items || []);
      setAuditLogs(auditRes?.items || []);
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    const id = setTimeout(() => {
      loadAll();
    }, 0);
    return () => clearTimeout(id);
  }, [loadAll]);

  const handleSaveDraft = async (e) => {
    e.preventDefault();
    setSaving(true);
    setError(null);
    setStatusMsg(null);
    try {
      const payload = {
        ...form,
        targetCity: form.targetCity.trim() || null,
      };
      if (editingId) {
        await announcementsApi.updateDraft(editingId, payload);
        setStatusMsg(`Draft announcement #${editingId} updated.`);
      } else {
        const res = await announcementsApi.createDraft(payload);
        setStatusMsg(`Draft announcement #${res?.announcementId} created.`);
      }
      setForm(EMPTY_FORM);
      setEditingId(null);
      setPreviewOpen(false);
      await loadAll();
    } catch (err) {
      setError(err);
    } finally {
      setSaving(false);
    }
  };

  const handlePublish = async (id) => {
    setError(null);
    setStatusMsg(null);
    try {
      const res = await announcementsApi.publish(id);
      setStatusMsg(`Announcement #${id} published to ${res?.deliveredCount ?? 0} user(s).`);
      await loadAll();
    } catch (err) {
      setError(err);
    }
  };

  const handleStatusChange = async (id, action) => {
    setError(null);
    setStatusMsg(null);
    try {
      if (action === 'deactivate') await announcementsApi.deactivate(id);
      else await announcementsApi.cancel(id);
      setStatusMsg(`Announcement #${id} updated.`);
      await loadAll();
    } catch (err) {
      setError(err);
    }
  };

  return (
    <div className="av-page-enter">
      <div className="mb-4">
        <h1 className="av-serif-heading h2 mb-1" style={{ color: 'var(--av-dark)' }}>Announcements &amp; Audit</h1>
        <p className="text-muted small mb-0">
          Create, preview, and publish targeted platform announcements to the notification centre.
        </p>
      </div>

      <ErrorBanner error={error} onRetry={loadAll} />
      {statusMsg && <div className="alert alert-success py-2 small">{statusMsg}</div>}

      <div className="av-card p-4 mb-4">
        <h2 className="h6 fw-bold mb-3">
          {editingId ? `Edit draft #${editingId}` : 'New announcement draft'}
        </h2>
        <form onSubmit={handleSaveDraft} className="row g-3">
          <div className="col-md-6">
            <label className="form-label small fw-semibold">Title *</label>
            <input
              type="text"
              required
              maxLength={200}
              className="av-input av-input-rounded"
              value={form.title}
              onChange={(e) => setForm((f) => ({ ...f, title: e.target.value }))}
            />
          </div>
          <div className="col-md-3">
            <label className="form-label small fw-semibold">Category</label>
            <select
              className="form-select av-select av-input-rounded"
              value={form.category}
              onChange={(e) => setForm((f) => ({ ...f, category: e.target.value }))}
            >
              <option value="General">General</option>
              <option value="Maintenance">Maintenance</option>
              <option value="Safety">Safety</option>
              <option value="Policy">Policy</option>
              <option value="Promotion">Promotion</option>
            </select>
          </div>
          <div className="col-md-3">
            <label className="form-label small fw-semibold">Priority</label>
            <select
              className="form-select av-select av-input-rounded"
              value={form.priority}
              onChange={(e) => setForm((f) => ({ ...f, priority: e.target.value }))}
            >
              <option value="Low">Low</option>
              <option value="Normal">Normal</option>
              <option value="High">High</option>
              <option value="Urgent">Urgent</option>
            </select>
          </div>
          <div className="col-12">
            <label className="form-label small fw-semibold">Message *</label>
            <textarea
              rows={3}
              required
              maxLength={1500}
              className="av-textarea"
              value={form.message}
              onChange={(e) => setForm((f) => ({ ...f, message: e.target.value }))}
            />
          </div>
          <div className="col-md-4">
            <label className="form-label small fw-semibold">Target audience</label>
            <select
              className="form-select av-select av-input-rounded"
              value={form.targetAudience}
              onChange={(e) => setForm((f) => ({ ...f, targetAudience: e.target.value }))}
            >
              <option value="All">All users</option>
              <option value="Customers">Customers only</option>
              <option value="Providers">Providers only</option>
            </select>
          </div>
          <div className="col-md-4">
            <label className="form-label small fw-semibold">Target city (optional)</label>
            <input
              type="text"
              className="av-input av-input-rounded"
              placeholder="e.g. Lahore, Karachi..."
              value={form.targetCity}
              onChange={(e) => setForm((f) => ({ ...f, targetCity: e.target.value }))}
            />
          </div>
          <div className="col-md-4 d-flex align-items-end gap-2">
            <button type="submit" disabled={saving} className="av-btn av-btn-aubergine av-btn-press">
              {saving ? 'Saving...' : editingId ? 'Update draft' : 'Save draft'}
            </button>
            <button
              type="button"
              className="av-btn av-btn-outline"
              onClick={() => setPreviewOpen((v) => !v)}
            >
              {previewOpen ? 'Hide preview' : 'Preview'}
            </button>
            {editingId && (
              <button
                type="button"
                className="av-btn av-btn-ghost"
                onClick={() => {
                  setEditingId(null);
                  setForm(EMPTY_FORM);
                }}
              >
                Cancel
              </button>
            )}
          </div>
        </form>

        {previewOpen && (
          <div className="mt-3 p-3 rounded-3 border" style={{ backgroundColor: 'var(--av-cream-alt)' }}>
            <div className="small text-muted mb-1">
              Preview ({form.category} · {form.priority} · {form.targetAudience}
              {form.targetCity ? ` · ${form.targetCity}` : ''})
            </div>
            <strong>[{form.priority}] {form.title || 'Untitled announcement'}</strong>
            <p className="mb-0 small mt-1">{form.message || 'No message body yet.'}</p>
          </div>
        )}
      </div>

      <div className="row g-4">
        <div className="col-lg-7">
          <div className="av-card p-4">
            <h2 className="h6 fw-bold mb-3">Announcements</h2>
            {loading ? (
              <LoadingState message="Loading announcements..." />
            ) : announcements.length === 0 ? (
              <EmptyState title="No announcements yet" description="Create a draft above to get started." />
            ) : (
              <div className="d-flex flex-column gap-3">
                {announcements.map((a) => (
                  <div key={a.announcementId} className="p-3 rounded-3 border" style={{ borderColor: 'var(--av-border)' }}>
                    <div className="d-flex flex-wrap justify-content-between gap-2 mb-1">
                      <strong>{a.title}</strong>
                      <span className="av-badge av-badge-neutral">{a.status}</span>
                    </div>
                    <p className="small text-muted mb-2">{a.message}</p>
                    <div className="small text-muted mb-2">
                      {a.category} · {a.priority} · Audience: {a.targetAudience}
                      {a.targetCity ? ` (${a.targetCity})` : ''} · Delivered: {a.deliveredCount}
                    </div>
                    <div className="d-flex flex-wrap gap-2">
                      {a.status === 'Draft' && (
                        <>
                          <button
                            type="button"
                            className="av-btn av-btn-aubergine btn-sm"
                            onClick={() => handlePublish(a.announcementId)}
                          >
                            Publish
                          </button>
                          <button
                            type="button"
                            className="av-btn av-btn-outline btn-sm"
                            onClick={() => {
                              setEditingId(a.announcementId);
                              setForm({
                                title: a.title,
                                message: a.message,
                                category: a.category,
                                priority: a.priority,
                                targetAudience: a.targetAudience,
                                targetCity: a.targetCity || '',
                              });
                            }}
                          >
                            Edit
                          </button>
                          <button
                            type="button"
                            className="av-btn av-btn-ghost btn-sm text-danger"
                            onClick={() => handleStatusChange(a.announcementId, 'cancel')}
                          >
                            Cancel
                          </button>
                        </>
                      )}
                      {a.status === 'Published' && (
                        <button
                          type="button"
                          className="av-btn av-btn-outline btn-sm text-danger"
                          onClick={() => handleStatusChange(a.announcementId, 'deactivate')}
                        >
                          Deactivate
                        </button>
                      )}
                    </div>
                  </div>
                ))}
              </div>
            )}
          </div>
        </div>

        <div className="col-lg-5">
          <div className="av-card p-4">
            <h2 className="h6 fw-bold mb-3">Admin audit history</h2>
            {auditLogs.length === 0 ? (
              <p className="small text-muted mb-0">No audit entries recorded yet.</p>
            ) : (
              <div className="d-flex flex-column gap-2">
                {auditLogs.map((log) => (
                  <div key={log.auditId} className="pb-2 border-bottom small" style={{ borderColor: 'var(--av-border)' }}>
                    <div className="fw-semibold">{log.actionType}</div>
                    <div className="text-muted">{log.summary}</div>
                    <div className="text-muted" style={{ fontSize: '0.74rem' }}>
                      {log.adminName} · {formatDateTimePkt(log.createdAtUtc)}
                    </div>
                  </div>
                ))}
              </div>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
