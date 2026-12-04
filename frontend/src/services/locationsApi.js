import { api } from './apiClient.js';

export const locationsApi = {
  getCountries: () => api.get('/api/locations/countries'),
  getProvinces: () => api.get('/api/locations/provinces'),
  getDistricts: (province = '') =>
    api.get(`/api/locations/districts${province ? `?province=${encodeURIComponent(province)}` : ''}`),
  getCities: (province = '', district = '') => {
    const params = new URLSearchParams();
    if (province) params.set('province', province);
    if (district) params.set('district', district);
    const qs = params.toString();
    return api.get(`/api/locations/cities${qs ? `?${qs}` : ''}`);
  },
  getAreas: (city = '', parentId = null) => {
    const params = new URLSearchParams();
    if (city) params.set('city', city);
    if (parentId) params.set('parentId', String(parentId));
    const qs = params.toString();
    return api.get(`/api/locations/areas${qs ? `?${qs}` : ''}`);
  },
  search: (q, type = '', limit = 20) => {
    const params = new URLSearchParams({ q, limit: String(limit) });
    if (type) params.set('type', type);
    return api.get(`/api/locations/search?${params.toString()}`);
  },
  getDetail: (id) => api.get(`/api/locations/${id}`),
  reverseLookup: (lat, lng) => api.get(`/api/locations/reverse?lat=${lat}&lng=${lng}`),
  getMetadata: () => api.get('/api/locations/metadata'),
  getJobDirections: (jobId, originLat = null, originLng = null) => {
    const params = new URLSearchParams();
    if (originLat != null && originLng != null) {
      params.set('originLat', String(originLat));
      params.set('originLng', String(originLng));
    }
    const qs = params.toString();
    return api.get(`/api/jobs/${jobId}/directions${qs ? `?${qs}` : ''}`);
  },
};
