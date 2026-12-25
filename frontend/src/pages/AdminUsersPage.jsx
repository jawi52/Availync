import { useCallback, useEffect, useState } from 'react';
import { ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { useAuth } from '../context/AuthContext.jsx';
import { adminApi } from '../services/adminApi.js';

export default function AdminUsersPage() {
  const { user: currentUser } = useAuth();
  const [users, setUsers] = useState([]);
  const [search, setSearch] = useState('');
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(null);
  const [successMsg, setSuccessMsg] = useState('');
  const [pendingConfirm, setPendingConfirm] = useState(null);
  const [busyId, setBusyId] = useState(null);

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

  const executeConfirmedAction = async () => {
    if (!pendingConfirm) return;
    const { type, target, role, assign } = pendingConfirm;
    setError(null);
    setSuccessMsg('');
    setBusyId(target.id);
    try {
      if (type === 'toggleActive') {
        if (target.isActive) await adminApi.deactivateUser(target.id);
        else await adminApi.reactivateUser(target.id);
        setSuccessMsg(`Account #${target.id} ${target.isActive ? 'deactivated' : 'reactivated'}.`);
      } else if (type === 'role') {
        await adminApi.updateUserRole(target.id, role, assign);
        setSuccessMsg(`${assign ? 'Assigned' : 'Removed'} ${role} role for user #${target.id}.`);
      }
      setPendingConfirm(null);
      await loadUsers(search);
    } catch (err) {
      setError(err);
    } finally {
      setBusyId(null);
    }
  };

  return (
    <div className="av-page-enter">
      <div className="mb-4">
        <h1 className="av-serif-heading h2 mb-1" style={{ color: 'var(--av-dark)' }}>Users</h1>
        <p className="text-muted small mb-0">Activate, deactivate, or manage user roles (all actions are audited).</p>
      </div>

      <ErrorBanner error={error} onRetry={() => loadUsers(search)} />
      {successMsg && (
        <div className="alert alert-success py-2 small" role="status">
          {successMsg}
        </div>
      )}

      {pendingConfirm && (
        <div className="alert alert-warning d-flex flex-wrap align-items-center justify-content-between gap-2 mb-3" role="alert">
          <div className="small">
            <strong>Confirm administrative action:</strong>{' '}
            {pendingConfirm.type === 'toggleActive'
              ? `${pendingConfirm.target.isActive ? 'Deactivate' : 'Reactivate'} ${pendingConfirm.target.email || `User #${pendingConfirm.target.id}`}?`
              : `${pendingConfirm.assign ? 'Assign' : 'Revoke'} ${pendingConfirm.role} role for ${pendingConfirm.target.email || `User #${pendingConfirm.target.id}`}?`}
          </div>
          <div className="d-flex gap-2">
            <button
              type="button"
              disabled={busyId === pendingConfirm.target.id}
              onClick={executeConfirmedAction}
              className="av-btn av-btn-coral btn-sm"
            >
              {busyId === pendingConfirm.target.id ? 'Applying...' : 'Confirm'}
            </button>
            <button
              type="button"
              onClick={() => setPendingConfirm(null)}
              className="av-btn av-btn-ghost btn-sm"
            >
              Cancel
            </button>
          </div>
        </div>
      )}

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
                  <th className="text-end">Actions</th>
                </tr>
              </thead>
              <tbody>
                {users.map((u) => {
                  const isSelf = currentUser?.id === u.id;
                  const isAdminRole = (u.roles || []).some((r) => r.toLowerCase() === 'admin');
                  return (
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
                        <div className="d-inline-flex gap-2">
                          <button
                            type="button"
                            disabled={isSelf}
                            onClick={() => setPendingConfirm({ type: 'toggleActive', target: u })}
                            className="av-btn av-btn-outline av-btn-press btn-sm py-1 px-3"
                          >
                            {u.isActive ? 'Deactivate' : 'Reactivate'}
                          </button>
                          <button
                            type="button"
                            disabled={isSelf && isAdminRole}
                            onClick={() =>
                              setPendingConfirm({
                                type: 'role',
                                target: u,
                                role: 'Admin',
                                assign: !isAdminRole,
                              })
                            }
                            className="av-btn av-btn-outline av-btn-press btn-sm py-1 px-3"
                          >
                            {isAdminRole ? 'Revoke Admin' : 'Grant Admin'}
                          </button>
                        </div>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
}
