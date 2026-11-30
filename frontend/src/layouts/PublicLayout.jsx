import Navbar from '../components/Navbar.jsx';
import Footer from '../components/Footer.jsx';

export default function PublicLayout({ children }) {
  return (
    <div className="d-flex flex-column min-vh-100" style={{ backgroundColor: 'var(--av-cream)' }}>
      <Navbar />
      <main className="flex-grow-1">{children}</main>
      <Footer />
    </div>
  );
}
