import { useEffect, useState } from 'react';
import { useLocation } from 'react-router-dom';

export default function MotionController() {
  const { pathname } = useLocation();
  const [showTop, setShowTop] = useState(false);

  // Sticky frosted-glass navbar & back-to-top visibility
  useEffect(() => {
    const onScroll = () => {
      const y = window.scrollY || 0;
      setShowTop(y > 380);
      const nav = document.querySelector('.av-navbar');
      if (nav) {
        nav.classList.toggle('is-scrolled', y > 18);
      }
    };
    onScroll();
    window.addEventListener('scroll', onScroll, { passive: true });
    return () => window.removeEventListener('scroll', onScroll);
  }, [pathname]);

  // Scroll reveal for sections on every route
  useEffect(() => {
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    const targets = Array.from(document.querySelectorAll('main section, .av-reveal-item'));
    if (targets.length === 0) return undefined;

    if (reduced || typeof IntersectionObserver === 'undefined') {
      targets.forEach((el) => el.classList.add('is-revealed'));
      return undefined;
    }

    const observer = new IntersectionObserver(
      (entries) => {
        entries.forEach((entry) => {
          if (entry.isIntersecting) {
            entry.target.classList.add('is-revealed');
            observer.unobserve(entry.target);
          }
        });
      },
      { threshold: 0.08, rootMargin: '0px 0px -30px 0px' }
    );

    targets.forEach((el, idx) => {
      if (el.classList.contains('av-hero')) {
        el.classList.remove('av-scroll-reveal');
        el.classList.add('is-revealed');
        return;
      }

      const children = el.querySelectorAll('.row > [class*="col-"]');
      children.forEach((child, cIdx) => {
        if (cIdx < 8) {
          child.classList.add('av-stagger-child');
          child.style.animationDelay = `${Math.min(cIdx * 45, 225)}ms`;
        }
      });

      const rect = el.getBoundingClientRect();
      if (idx === 0 || rect.top < window.innerHeight * 0.95) {
        el.classList.add('is-revealed');
      } else {
        el.classList.add('av-scroll-reveal');
        observer.observe(el);
      }
    });

    return () => observer.disconnect();
  }, [pathname]);

  // Magnetic buttons, subtle 3D tilt, and cursor spotlight on desktop pointers
  useEffect(() => {
    const isFinePointer = window.matchMedia('(pointer: fine)').matches;
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    if (!isFinePointer || reduced) return undefined;

    const handleMouseMove = (e) => {
      const btn = e.target.closest('.av-btn-aubergine, .av-btn-coral, .av-btn-white');
      if (btn && !btn.disabled) {
        const rect = btn.getBoundingClientRect();
        const dx = ((e.clientX - rect.left) / rect.width - 0.5) * 8;
        const dy = ((e.clientY - rect.top) / rect.height - 0.5) * 6;
        btn.style.transform = `translate3d(${dx.toFixed(1)}px, ${dy.toFixed(1)}px, 0)`;
      }

      const card = e.target.closest('.av-card-wavy, .av-card-gradient, .av-tilt-card');
      if (card) {
        const rect = card.getBoundingClientRect();
        const px = (e.clientX - rect.left) / rect.width;
        const py = (e.clientY - rect.top) / rect.height;
        card.style.setProperty('--mx', `${(px * 100).toFixed(1)}%`);
        card.style.setProperty('--my', `${(py * 100).toFixed(1)}%`);
        const rx = (0.5 - py) * 5;
        const ry = (px - 0.5) * 5;
        card.style.transform = `perspective(900px) rotateX(${rx.toFixed(2)}deg) rotateY(${ry.toFixed(2)}deg) translateY(-2px)`;
      }
    };

    const handleMouseOut = (e) => {
      const btn = e.target.closest('.av-btn-aubergine, .av-btn-coral, .av-btn-white');
      if (btn && (!e.relatedTarget || !btn.contains(e.relatedTarget))) {
        btn.style.transform = '';
      }
      const card = e.target.closest('.av-card-wavy, .av-card-gradient, .av-tilt-card');
      if (card && (!e.relatedTarget || !card.contains(e.relatedTarget))) {
        card.style.transform = '';
      }
    };

    document.addEventListener('mousemove', handleMouseMove, { passive: true });
    document.addEventListener('mouseout', handleMouseOut, { passive: true });
    return () => {
      document.removeEventListener('mousemove', handleMouseMove);
      document.removeEventListener('mouseout', handleMouseOut);
    };
  }, []);

  return (
    <button
      type="button"
      onClick={() => window.scrollTo({ top: 0, behavior: 'smooth' })}
      aria-label="Back to top"
      className={`av-back-to-top ${showTop ? 'is-visible' : ''}`}
    >
      <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.4" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
        <polyline points="18 15 12 9 6 15" />
      </svg>
    </button>
  );
}
