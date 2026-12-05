import { Link } from 'react-router-dom';

const links = [['/', 'Overview'], ['/reports', 'Reports'], ['/users', 'Accounts'], ['/calendar', 'Calendar'], ['/settings', 'Settings']];

export default function Footer() {
    return (
        <footer className="admin-footer adminFooter">
            <p>Copyright &copy; {new Date().getFullYear()} <Link to="/">SocialButterfly</Link></p>
            <nav aria-label="Admin footer">
                {links.map(([to, label]) => <Link key={to} to={to}>{label}</Link>)}
            </nav>
        </footer>
    );
}
