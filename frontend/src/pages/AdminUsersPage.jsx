import { useCallback, useEffect, useState } from 'react';
import { ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { adminApi } from '../services/adminApi.js';

export default function AdminUsersPage() {
  const [users, setUsers] = useState([]);
  const [search, setSearch] = useState('');
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(null);

  const loadUsers = useCallback(async (q = search) => {
    setLoading(true);
    setError(null);
    try {
      const res = await adminApi.getUsers({ page: 1, pageSize: 50, search: q.trim() });
      setUsers(res?.items || []);
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  }, [search]);

  useEffect(() => {
    const timer = setTimeout(() => {
      loadUsers(search);
    }, 220);
    return () => clearTimeout(timer);
  }, [search, loadUsers]);

  const handleToggleActive = async (u) => {
    setError(null);
    try {
      if (u.isActive) await adminApi.deactivateUser(u.id);
      else await adminApi.reactivateUser(u.id);
      await loadUsers(search);
    } catch (err) {
      setError(err);
    }
  };

  return (
    <div className="av-page-enter">
      <div className="mb-4">
        <h1 className="av-serif-heading h2 mb-1" style={{ color: 'var(--av-dark)' }}>Users</h1>
        <p className="text-muted small mb-0">Activate or deactivate accounts.</p>
      </div>

      <ErrorBanner error={error} onRetry={() => loadUsers(search)} />

      <div className="av-card p-4">
        <div className="mb-3" style={{ maxWidth: 280 }}>
          <input
            type="search"
            className="av-input av-input-pill"
            placeholder="Search users"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            aria-label="Search users"
          />
        </div>

        {loading ? (
          <LoadingState message="Loading users..." />
        ) : users.length === 0 ? (
          <p className="small text-muted mb-0">No matching users found.</p>
        ) : (
          <div className="table-responsive">
            <table className="table align-middle mb-0">
              <thead>
                <tr className="small text-muted">
                  <th>Name</th>
                  <th>Email</th>
                  <th>Role</th>
                  <th>Status</th>
                  <th className="text-end">Action</th>
                </tr>
              </thead>
              <tbody>
                {users.map((u) => (
                  <tr key={u.id}>
                    <td className="fw-medium">{u.displayName || '—'}</td>
                    <td className="text-muted small">{u.email}</td>
                    <td className="small">{(u.roles || []).join(', ') || 'Customer'}</td>
                    <td>
                      <span className={`av-tag ${u.isActive ? 'av-tag-cream' : 'av-tag-danger'}`}>
                        {u.isActive ? 'Active' : 'Deactivated'}
                      </span>
                    </td>
                    <td className="text-end">
                      <button
                        type="button"
                        onClick={() => handleToggleActive(u)}
                        className="av-btn av-btn-outline av-btn-press btn-sm py-1 px-3"
                      >
                        {u.isActive ? 'Deactivate' : 'Reactivate'}
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
}
