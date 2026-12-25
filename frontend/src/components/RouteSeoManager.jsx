import { useEffect } from 'react';
import { useLocation } from 'react-router-dom';

const PUBLIC_SEO = [
  {
    match: (p) => p === '/',
    title: 'Availync — Trusted Local Service Providers Across Pakistan',
    description:
      'Discover vetted electricians, plumbers, AC technicians, carpenters, and local professionals across Pakistan with real availability and transparent offer negotiation.',
    index: true,
    type: 'website',
  },
  {
    match: (p) => p === '/explore',
    title: 'Explore Local Services & Categories in Pakistan | Availync',
    description:
      'Browse local home and technical service categories across Lahore, Karachi, Islamabad, Rawalpindi, Faisalabad, Multan, Peshawar, and Quetta.',
    index: true,
    type: 'website',
  },
  {
    match: (p) => p === '/search',
    title: 'Search Local Service Providers | Availync',
    description: 'Search local professionals on Availync by category, area, radius, availability window, and PKR budget.',
    index: false,
    type: 'website',
  },
  {
    match: (p) => p.startsWith('/providers/'),
    title: 'Service Provider Profile | Availync',
    description: 'View public services, skills, verified reviews, and coverage radius for an Availync service provider.',
    index: true,
    type: 'profile',
  },
  {
    match: (p) => p === '/legal/terms',
    title: 'Terms and Conditions | Availync',
    description: 'Read Availync Terms and Conditions governing marketplace discovery, offers, jobs, and provider obligations.',
    index: true,
    type: 'article',
  },
  {
    match: (p) => p === '/legal/privacy',
    title: 'Privacy Policy | Availync',
    description: 'Learn how Availync handles account data, location privacy, message retention, and Gemini/Groq AI processing.',
    index: true,
    type: 'article',
  },
  {
    match: (p) => p === '/legal/cookies',
    title: 'Cookie Policy | Availync',
    description: 'Details on strictly necessary security cookies and optional analytics/marketing consent controls on Availync.',
    index: true,
    type: 'article',
  },
  {
    match: (p) => p.startsWith('/legal/'),
    title: 'Legal & Platform Policies | Availync',
    description: 'Platform legal, safety, GPS location privacy, and acceptable use policies for Availync users and providers.',
    index: true,
    type: 'article',
  },
];

function upsertMeta(attrName, attrValue, content) {
  let el = document.head.querySelector(`meta[${attrName}="${attrValue}"]`);
  if (!el) {
    el = document.createElement('meta');
    el.setAttribute(attrName, attrValue);
    document.head.appendChild(el);
  }
  el.setAttribute('content', content);
}

function upsertLink(rel, href) {
  let el = document.head.querySelector(`link[rel="${rel}"]`);
  if (!el) {
    el = document.createElement('link');
    el.setAttribute('rel', rel);
    document.head.appendChild(el);
  }
  el.setAttribute('href', href);
}

export default function RouteSeoManager() {
  const { pathname } = useLocation();

  useEffect(() => {
    const matched = PUBLIC_SEO.find((entry) => entry.match(pathname));
    const isPrivateOrAuth = !matched || !matched.index;

    const title = matched?.title || 'Availync Account & Workspace';
    const description =
      matched?.description ||
      'Private Availync workspace for managing requests, offers, availability, jobs, notifications, or administration.';
    const rawOrigin = window.location.origin;
    const origin = /^https?:\/\/www\.availync\.app$/i.test(rawOrigin)
      ? 'https://availync.app'
      : rawOrigin;
    const canonicalUrl = `${origin}${pathname === '/' ? '' : pathname}`;

    document.title = title;
    upsertMeta('name', 'description', description);
    upsertMeta('name', 'robots', isPrivateOrAuth ? 'noindex,nofollow' : 'index,follow');
    upsertLink('canonical', canonicalUrl);

    upsertMeta('property', 'og:site_name', 'Availync');
    upsertMeta('property', 'og:type', matched?.type || 'website');
    upsertMeta('property', 'og:title', title);
    upsertMeta('property', 'og:description', description);
    upsertMeta('property', 'og:url', canonicalUrl);

    const ldId = 'availync-ld-json';
    let ldScript = document.getElementById(ldId);
    if (pathname === '/') {
      if (!ldScript) {
        ldScript = document.createElement('script');
        ldScript.id = ldId;
        ldScript.type = 'application/ld+json';
        document.head.appendChild(ldScript);
      }
      ldScript.textContent = JSON.stringify({
        '@context': 'https://schema.org',
        '@graph': [
          {
            '@type': 'Organization',
            name: 'Availync',
            url: origin,
          },
          {
            '@type': 'WebSite',
            name: 'Availync',
            url: origin,
            potentialAction: {
              '@type': 'SearchAction',
              target: `${origin}/search?nlq={search_term_string}`,
              'query-input': 'required name=search_term_string',
            },
          },
        ],
      });
    } else if (ldScript) {
      ldScript.remove();
    }
  }, [pathname]);

  return null;
}
