/**
 * Shared Availync brand logo combining the brand symbol and wordmark.
 */
export default function BrandLogo({ suffix = '', inverted = false, height = 38, showSymbol = true }) {
  const iconSize = Math.round(height * 0.84);
  return (
    <span className="d-inline-flex align-items-center gap-2" style={{ lineHeight: 1 }}>
      {showSymbol && (
        <img
          src="/favicon.png"
          alt=""
          aria-hidden="true"
          style={{
            height: `${iconSize}px`,
            width: `${iconSize}px`,
            objectFit: 'contain',
            display: 'block',
            borderRadius: '8px',
            flexShrink: 0,
            filter: inverted ? 'brightness(0) invert(1)' : undefined,
          }}
        />
      )}
      <img
        src="/logo.png"
        alt="Availync"
        style={{
          height: `${height}px`,
          width: 'auto',
          display: 'block',
          transform: 'translateY(2px)',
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
