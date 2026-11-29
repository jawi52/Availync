import { api } from './apiClient.js';

export const providersApi = {
  getPublicProvider: (id) => api.get(`/api/providers/${id}`),
  getProviderReviews: (providerUserId, page = 1, pageSize = 20) =>
    api.get(`/api/providers/${providerUserId}/reviews?page=${page}&pageSize=${pageSize}`),
  getMyProfile: () => api.get('/api/provider/profile'),
  saveMyProfile: (payload) => api.put('/api/provider/profile', payload),
  getMyListings: () => api.get('/api/provider/listings'),
  createListing: (payload) => api.post('/api/provider/listings', payload),
  updateListing: (id, payload) => api.put(`/api/provider/listings/${id}`, payload),
  deleteListing: (id) => api.delete(`/api/provider/listings/${id}`),
  getMyPortfolio: () => api.get('/api/provider/portfolio'),
  createPortfolioItem: (payload) => api.post('/api/provider/portfolio', payload),
  updatePortfolioItem: (id, payload) => api.put(`/api/provider/portfolio/${id}`, payload),
  deletePortfolioItem: (id) => api.delete(`/api/provider/portfolio/${id}`),
};
