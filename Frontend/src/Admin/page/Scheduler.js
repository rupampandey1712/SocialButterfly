import Schedule from '../component/Schedule';
import '../moderation.css';

/** Posting calendar built from real post dates (GET /api/Admin/PostByDate). No sample metrics. */
export default function Scheduler() {
    return (
        <main className="modPage" id="main-content">
            <header className="modPageHeader">
                <div><p className="modKicker">Activity</p><h1>Posting calendar</h1></div>
                <p>When members published posts.</p>
            </header>
            <div className="h-[600px]">
                <Schedule />
            </div>
        </main>
    );
}
