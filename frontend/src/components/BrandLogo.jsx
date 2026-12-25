import { useState } from 'react';

/**
 * Shared Availync brand logo combining the brand symbol and wordmark.
 */
export default function BrandLogo({ suffix = '', inverted = false, height = 38, showSymbol = true }) {
  const [symbolFailed, setSymbolFailed] = useState(false);
  const [wordmarkFailed, setWordmarkFailed] = useState(false);
  const iconSize = Math.round(height * 0.84);
  const fallbackColor = inverted ? '#FFFFFF' : 'var(--av-aubergine, #1F4B3F)';

  return (
    <span className="d-inline-flex align-items-center gap-2" style={{ lineHeight: 1 }}>
      {showSymbol && !symbolFailed && (
        <img
          src="/favicon.png"
          alt=""
          aria-hidden="true"
          onError={() => setSymbolFailed(true)}
          style={{
            height: `${iconSize}px`,
            width: `${iconSize}px`,
            objectFit: 'contain',
            display: 'block',
            borderRadius: '8px',
            flexShrink: 0,
            border: inverted ? '1px solid rgba(255,255,255,0.28)' : 'none',
            backgroundColor: inverted ? 'var(--av-aubergine, #1F4B3F)' : 'transparent',
          }}
        />
      )}
      {!wordmarkFailed ? (
        <img
          src="/logo.png"
          alt="Availync"
          onError={() => setWordmarkFailed(true)}
          style={{
            height: `${height}px`,
            width: 'auto',
            display: 'block',
            transform: 'translateY(2px)',
            filter: inverted ? 'brightness(0) invert(1)' : undefined,
          }}
        />
      ) : (
        <span
          style={{
            fontWeight: 800,
            fontSize: `${Math.max(18, Math.round(height * 0.56))}px`,
            letterSpacing: '-0.03em',
            color: fallbackColor,
          }}
        >
          Availync
        </span>
      )}
      {suffix ? (
        <span
          style={{
            fontWeight: 600,
            fontSize: '0.85rem',
            color: fallbackColor,
            opacity: 0.85,
          }}
        >
          {suffix}
        </span>
      ) : null}
    </span>
  );
}
