import { useEffect, useRef } from 'react'
import { createPortal } from 'react-dom'

/**
 * Viewport-centered modal rendered into document.body via React Portal so
 * ancestor transforms, sticky headers, or overflow rules never clip or offset it.
 */
export default function Modal({ open = true, onClose, wide = false, ariaLabel = 'Dialog', children }) {
  const cardRef = useRef(null)

  useEffect(() => {
    if (!open) return undefined
    const previousOverflow = document.body.style.overflow
    document.body.style.overflow = 'hidden'

    const onKeyDown = (event) => {
      if (event.key === 'Escape') onClose?.()
    }
    window.addEventListener('keydown', onKeyDown)

    const rafId = window.requestAnimationFrame(() => {
      cardRef.current?.focus({ preventScroll: true })
    })

    return () => {
      window.cancelAnimationFrame(rafId)
      window.removeEventListener('keydown', onKeyDown)
      document.body.style.overflow = previousOverflow
    }
  }, [open, onClose])

  if (!open) return null

  return createPortal(
    <div
      className="modal-backdrop"
      role="dialog"
      aria-modal="true"
      aria-label={ariaLabel}
      onMouseDown={(e) => {
        if (e.target === e.currentTarget) onClose?.()
      }}
    >
      <div
        ref={cardRef}
        tabIndex={-1}
        className={`modal-card ${wide ? 'modal-wide' : ''}`}
      >
        <button type="button" className="modal-close" onClick={onClose} aria-label="Close">
          ×
        </button>
        {children}
      </div>
    </div>,
    document.body
  )
}
