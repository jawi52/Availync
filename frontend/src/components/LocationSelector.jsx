import { useMemo } from 'react'
import { findAreaCoordinates, getAreasForCity, getCities } from '../data/pakistanLocations'

/**
 * Two-stage Pakistan-wide hierarchical location selector (City -> Area).
 * Changing the city clears any previously selected area and coordinates.
 */
export default function LocationSelector({
  city = '',
  area = '',
  onChange,
  cityLabel = 'City',
  areaLabel = 'Area',
  required = false,
  error = '',
  disabled = false,
  pill = false,
}) {
  const cities = useMemo(() => getCities(), [])
  const areas = useMemo(() => getAreasForCity(city), [city])

  const handleCityChange = (e) => {
    const nextCity = e.target.value
    onChange({
      city: nextCity,
      area: '',
      latitude: null,
      longitude: null,
      label: '',
    })
  }

  const handleAreaChange = (e) => {
    const nextArea = e.target.value
    const coords = findAreaCoordinates(city, nextArea)
    onChange({
      city,
      area: nextArea,
      latitude: coords ? coords.latitude : null,
      longitude: coords ? coords.longitude : null,
      label: coords ? coords.label : '',
    })
  }

  const fieldClass = pill ? 'field field-pill' : 'field'

  return (
    <div className="location-hierarchy">
      <div className="location-hierarchy-grid">
        <label className={fieldClass}>
          <span>
            {cityLabel}
            {required ? ' *' : ''}
          </span>
          <select
            aria-label={cityLabel}
            value={city}
            onChange={handleCityChange}
            disabled={disabled}
          >
            <option value="">Select city</option>
            {cities.map((cityName) => (
              <option key={cityName} value={cityName}>
                {cityName}
              </option>
            ))}
          </select>
        </label>

        <label className={fieldClass}>
          <span>
            {areaLabel}
            {required ? ' *' : ''}
          </span>
          <select
            aria-label={areaLabel}
            value={area}
            onChange={handleAreaChange}
            disabled={disabled || !city}
          >
            <option value="">{city ? `Select area in ${city}` : 'Select a city first'}</option>
            {areas.map((item) => (
              <option key={`${city}-${item.name}`} value={item.name}>
                {item.name}
              </option>
            ))}
          </select>
        </label>
      </div>
      {error && <small className="field-error">{error}</small>}
    </div>
  )
}
