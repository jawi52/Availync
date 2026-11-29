import test from 'node:test'
import assert from 'node:assert/strict'
import {
  PAKISTAN_CITIES,
  getCities,
  getAreasForCity,
  findAreaCoordinates,
  resolveBackendAreaId,
  inferCityAndAreaFromProfile,
} from '../src/data/pakistanLocations.js'

test('Pakistan cities include major cities and return empty areas when no city is selected', () => {
  const cities = getCities()
  assert.ok(cities.includes('Lahore'))
  assert.ok(cities.includes('Karachi'))
  assert.ok(cities.includes('Islamabad'))
  assert.ok(cities.includes('Peshawar'))
  assert.ok(cities.includes('Quetta'))
  assert.deepEqual(getAreasForCity(''), [])
  assert.deepEqual(getAreasForCity(null), [])
})

test('Selecting Lahore returns Lahore areas including Anarkali; changing to Karachi returns only Karachi areas', () => {
  const lahoreAreas = getAreasForCity('Lahore').map((a) => a.name)
  assert.ok(lahoreAreas.includes('Anarkali'))
  assert.ok(lahoreAreas.includes('Gulberg'))
  assert.ok(!lahoreAreas.includes('Clifton'))

  const karachiAreas = getAreasForCity('Karachi').map((a) => a.name)
  assert.ok(karachiAreas.includes('Clifton'))
  assert.ok(!karachiAreas.includes('Anarkali'))
  assert.equal(findAreaCoordinates('Karachi', 'Anarkali'), null)
})

test('findAreaCoordinates returns valid coordinates and label for any supported city/area', () => {
  const islamabad = findAreaCoordinates('Islamabad', 'F-7')
  assert.ok(islamabad)
  assert.equal(islamabad.label, 'F-7, Islamabad')
  assert.ok(islamabad.latitude > 33 && islamabad.longitude > 72)

  const lahore = findAreaCoordinates('Lahore', 'Anarkali')
  assert.ok(lahore)
  assert.equal(lahore.label, 'Anarkali, Lahore')
})

test('resolveBackendAreaId maps Lahore areas to backend IDs and returns null for other cities', () => {
  const backendAreas = [
    { id: 13, name: 'Anarkali' },
    { id: 2, name: 'Gulberg' },
  ]
  assert.equal(resolveBackendAreaId('Lahore', 'Anarkali', backendAreas), 13)
  assert.equal(resolveBackendAreaId('Karachi', 'Clifton', backendAreas), null)
})

test('inferCityAndAreaFromProfile recovers city and area from areaName or coordinates', () => {
  assert.deepEqual(
    inferCityAndAreaFromProfile({ areaName: 'Anarkali' }, []),
    { city: 'Lahore', area: 'Anarkali' }
  )
  const clifton = PAKISTAN_CITIES.find((c) => c.name === 'Karachi').areas.find((a) => a.name === 'Clifton')
  assert.deepEqual(
    inferCityAndAreaFromProfile({ latitude: clifton.latitude, longitude: clifton.longitude }, []),
    { city: 'Karachi', area: 'Clifton' }
  )
})
