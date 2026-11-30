import { api } from './apiClient.js';

export const catalogueApi = {
  getCategories: () => api.get('/api/catalogue/categories'),
  getCategorySkills: (categoryId) => api.get(`/api/catalogue/categories/${categoryId}/skills`),
  getAreas: () => api.get('/api/catalogue/areas'),
  getHealthDb: () => api.get('/api/health/db'),
};
