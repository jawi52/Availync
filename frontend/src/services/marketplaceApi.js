import { api } from './apiClient.js';

export const marketplaceApi = {
  createRequest: (payload) => api.post('/api/requests', payload),
  getMyRequests: (page = 1, pageSize = 20) => api.get(`/api/requests/my-requests?page=${page}&pageSize=${pageSize}`),
  getInboxRequests: (page = 1, pageSize = 20) => api.get(`/api/requests/inbox?page=${page}&pageSize=${pageSize}`),
  getRequestDetail: (id) => api.get(`/api/requests/${id}`),
  cancelRequest: (id, reason = null) => api.post(`/api/requests/${id}/cancel`, reason ? { reason } : {}),

  submitOffer: (requestId, payload) => api.post(`/api/requests/${requestId}/offers`, payload),
  counterOffer: (offerId, payload) => api.post(`/api/offers/${offerId}/counter`, payload),
  acceptOffer: (offerId) => api.post(`/api/offers/${offerId}/accept`, {}),
  rejectOffer: (offerId) => api.post(`/api/offers/${offerId}/reject`, {}),
  withdrawOffer: (offerId) => api.post(`/api/offers/${offerId}/withdraw`, {}),

  getMyJobs: (page = 1, pageSize = 20, status = '', role = '') => {
    const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
    if (status) params.set('status', status);
    if (role) params.set('role', role);
    return api.get(`/api/jobs/my-jobs?${params.toString()}`);
  },
  startJob: (id) => api.post(`/api/jobs/${id}/start`, {}),
  completeJob: (id) => api.post(`/api/jobs/${id}/complete`, {}),
  cancelJob: (id, reason) => api.post(`/api/jobs/${id}/cancel`, { reason }),
  submitReview: (jobId, rating, comment) => api.post(`/api/jobs/${jobId}/review`, { rating, comment }),

  proposeInspection: (requestId, payload) => api.post(`/api/requests/${requestId}/inspections`, payload),
  getMyInspections: (page = 1, pageSize = 20, status = '', role = '') => {
    const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
    if (status) params.set('status', status);
    if (role) params.set('role', role);
    return api.get(`/api/inspections/my?${params.toString()}`);
  },
  getInspectionDetail: (id) => api.get(`/api/inspections/${id}`),
  acceptInspection: (id) => api.post(`/api/inspections/${id}/accept`, {}),
  rejectInspection: (id) => api.post(`/api/inspections/${id}/reject`, {}),
  cancelInspection: (id, reason) => api.post(`/api/inspections/${id}/cancel`, { reason }),
  startInspection: (id) => api.post(`/api/inspections/${id}/start`, {}),
  completeInspection: (id) => api.post(`/api/inspections/${id}/complete`, {}),
  sendFinalOfferFromInspection: (id, payload) => api.post(`/api/inspections/${id}/final-offer`, payload),

  getCustomerDashboard: () => api.get('/api/dashboard/customer'),
  getProviderDashboard: () => api.get('/api/dashboard/provider'),
  getAdminDashboard: () => api.get('/api/dashboard/admin'),
};
