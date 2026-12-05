/**
 * Shared Availync brand logo wordmark.
 */
export default function BrandLogo({ suffix = '', inverted = false, height = 40 }) {
  return (
    <span className="d-inline-flex align-items-center gap-2" style={{ lineHeight: 1 }}>
      <img
        src="/logo.png"
        alt="Availync"
        style={{
          height: `${height}px`,
          width: 'auto',
          display: 'block',
          transform: 'translateY(3px)',
          filter: inverted ? 'brightness(0) invert(1)' : undefined,
        }}
      />
      {suffix ? (
        <span
          style={{
            fontWeight: 600,
            fontSize: '0.85rem',
            color: inverted ? '#FFFFFF' : 'var(--av-aubergine, #1F4B3F)',
            opacity: 0.85,
          }}
        >
          {suffix}
        </span>
      ) : null}
    </span>
  );
}
