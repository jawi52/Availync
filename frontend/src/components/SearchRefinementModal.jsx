import { useEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { catalogueApi } from '../services/catalogueApi.js';

export default function SearchRefinementModal({
  isOpen,
  category,
  onClose,
  onComplete,
  onChangeSearch,
}) {
  const [skills, setSkills] = useState([]);
  const [selectedSkillIds, setSelectedSkillIds] = useState([]);
  const [loading, setLoading] = useState(false);
  const dialogRef = useRef(null);

  useEffect(() => {
    if (!isOpen) return undefined;
    const prevOverflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';

    const handleKeyDown = (e) => {
      if (e.key === 'Escape') onClose?.();
    };
    window.addEventListener('keydown', handleKeyDown);
    const rafId = window.requestAnimationFrame(() => {
      dialogRef.current?.focus({ preventScroll: true });
    });

    return () => {
      window.cancelAnimationFrame(rafId);
      window.removeEventListener('keydown', handleKeyDown);
      document.body.style.overflow = prevOverflow;
    };
  }, [isOpen, onClose]);

  useEffect(() => {
    if (!isOpen || !category?.id) return;
    let cancelled = false;
    queueMicrotask(() => {
      if (cancelled) return;
      setLoading(true);
      setSelectedSkillIds([]);
      catalogueApi
        .getCategorySkills(category.id)
        .then((data) => {
          if (!cancelled) setSkills(Array.isArray(data) ? data : []);
        })
        .catch(() => {
          if (!cancelled) setSkills([]);
        })
        .finally(() => {
          if (!cancelled) setLoading(false);
        });
    });
    return () => {
      cancelled = true;
    };
  }, [isOpen, category?.id]);

  if (!isOpen || !category) return null;

  const toggleSkill = (skillId) => {
    setSelectedSkillIds((prev) =>
      prev.includes(skillId) ? prev.filter((id) => id !== skillId) : [...prev, skillId]
    );
  };

  return createPortal(
    <div
      className="av-modal-backdrop position-fixed top-0 start-0 w-100 h-100 d-flex align-items-center justify-content-center p-3"
      style={{
        backgroundColor: 'rgba(30, 39, 51, 0.65)',
        zIndex: 1200,
        overflowY: 'auto',
        overscrollBehavior: 'contain',
      }}
      role="dialog"
      aria-modal="true"
      aria-labelledby="refine-modal-title"
      onMouseDown={(e) => {
        if (e.target === e.currentTarget) onClose?.();
      }}
    >
      <div
        ref={dialogRef}
        tabIndex={-1}
        className="av-modal-dialog bg-white shadow-lg w-100 d-flex flex-column"
        style={{
          maxWidth: 520,
          maxHeight: 'min(90dvh, 680px)',
          borderRadius: 'var(--av-radius-md)',
          overflow: 'hidden',
          margin: 'auto',
          outline: 'none',
        }}
      >
        <div style={{ height: 4, backgroundColor: '#F3ECE2' }}>
          <div style={{ width: '48%', height: '100%', backgroundColor: 'var(--av-coral)' }} />
        </div>

        <div className="p-4">
          <div className="d-flex align-items-center justify-content-between mb-3">
            <button
              type="button"
              className="av-btn av-btn-ghost p-1"
              onClick={onClose}
              aria-label="Back"
            >
              &larr;
            </button>
            <div className="text-center">
              <div className="fw-bold">{category.name}</div>
              <button
                type="button"
                onClick={onChangeSearch}
                className="btn btn-link p-0 text-decoration-none small fw-semibold"
                style={{ color: 'var(--av-coral)' }}
              >
                Change search
              </button>
            </div>
            <button
              type="button"
              className="av-btn av-btn-ghost p-1"
              onClick={onClose}
              aria-label="Close"
            >
              &#10005;
            </button>
          </div>

          <h2 id="refine-modal-title" className="h4 fw-bold text-center mb-3">
            What kind of {category.name.toLowerCase()} work do you need?
          </h2>

          {loading ? (
            <div className="text-center py-4 text-muted small">Loading skills...</div>
          ) : skills.length === 0 ? (
            <p className="text-muted text-center small py-3">
              No specific skill filters found for this category. Continue to view all matching providers.
            </p>
          ) : (
            <div className="divide-y mb-4" style={{ maxHeight: 280, overflowY: 'auto' }}>
              {skills.map((skill) => {
                const checked = selectedSkillIds.includes(skill.id);
                return (
                  <label
                    key={skill.id}
                    className="d-flex align-items-center gap-3 py-2 px-2 border-bottom"
                    style={{ cursor: 'pointer', borderColor: 'var(--av-border)' }}
                  >
                    <input
                      type="checkbox"
                      className="form-check-input mt-0"
                      checked={checked}
                      onChange={() => toggleSkill(skill.id)}
                    />
                    <span className="fw-medium">{skill.name}</span>
                  </label>
                );
              })}
            </div>
          )}

          <div className="d-flex align-items-center justify-content-center gap-3 pt-2">
            <button
              type="button"
              className="av-btn av-btn-ghost av-btn-press"
              onClick={() => onComplete([])}
            >
              Skip
            </button>
            <button
              type="button"
              className="av-btn av-btn-aubergine av-btn-press px-4"
              onClick={() => onComplete(selectedSkillIds)}
            >
              Next
            </button>
          </div>
        </div>
      </div>
    </div>,
    document.body
  );
}
