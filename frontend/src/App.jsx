import { useEffect, useState } from 'react'

export default function App() {
  const [status, setStatus] = useState('Checking...')

  useEffect(() => {
    fetch('/api/health/db')
      .then((r) => r.json())
      .then((d) => setStatus(d.database))
      .catch(() => setStatus('API not reachable'))
  }, [])

  return <h1>Availync – Database: {status}</h1>
}
