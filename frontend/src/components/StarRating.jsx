export default function StarRating({ rating = 0, count = null, showLabel = true }) {
  const numeric = Number(rating) || 0;
  const fullStars = Math.round(numeric);
  const label = numeric >= 4.5 ? 'Great' : numeric >= 3.5 ? 'Good' : numeric > 0 ? 'Rated' : 'New';

  return (
    <span className="d-inline-flex align-items-center gap-1 flex-wrap" style={{ fontSize: '0.88rem' }}>
      {showLabel && numeric > 0 && (
        <span className="fw-bold" style={{ color: '#C67A12' }}>
          {label} {numeric.toFixed(1)}
        </span>
      )}
      <span aria-label={`${numeric.toFixed(1)} out of 5 stars`} style={{ color: 'var(--av-amber)', letterSpacing: '1px' }}>
        {[1, 2, 3, 4, 5].map((i) => (
          <span key={i}>{i <= fullStars ? '★' : '☆'}</span>
        ))}
      </span>
      {count !== null && count !== undefined && (
        <span className="text-muted">({count})</span>
      )}
    </span>
  );
}
