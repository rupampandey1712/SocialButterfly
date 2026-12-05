import { useEffect, useState } from "react";
import { Link } from "react-router-dom";
import { LegalLinks } from "../../components/privacy/PrivacyControls";
import { timeAgo } from "../../utils/time";
import { ACTION_LABELS, fetchModerationHistory, fetchModerationSummary } from "../../utils/moderation";
import "../moderation.css";

/** Administrator home: live moderation counts (from the database) and recent actions. */
export default function Dashboard() {
  const [summary, setSummary] = useState(null);
  const [history, setHistory] = useState([]);
  const [error, setError] = useState("");
  useEffect(() => {
    fetchModerationSummary().then(setSummary).catch(() => setError("Moderation statistics are unavailable."));
    fetchModerationHistory().then(setHistory).catch(() => setHistory([]));
  }, []);

  return (
    <main className="modPage" id="main-content">
      <header className="modPageHeader">
        <div><p className="modKicker">SocialButterfly</p><h1>Community administration</h1></div>
        <p>Review reports, manage accounts and guardian permissions. Every action is recorded in the moderation log.</p>
      </header>
      {error && <p role="alert" className="modError">{error}</p>}
      <div className="modStats">
        <Link to="/reports" className="modStat isHighlight"><strong>{summary?.openReports ?? "…"}</strong><span>Open reports</span></Link>
        <Link to="/users" className="modStat"><strong>{summary?.totalAccounts ?? "…"}</strong><span>Member accounts</span></Link>
        <Link to="/users?filter=suspended" className="modStat"><strong>{summary?.suspendedAccounts ?? "…"}</strong><span>Suspended</span></Link>
        <Link to="/users?filter=private" className="modStat"><strong>{summary?.privateAccounts ?? "…"}</strong><span>Private accounts</span></Link>
      </div>

      <section className="modSection">
        <h2>Recent moderation</h2>
        {history.length === 0 ? <p className="modMuted">No moderation actions yet.</p> : (
          <ul className="modHistory">
            {history.map((a) => (
              <li key={a.id}>
                <strong>{ACTION_LABELS[a.action] || a.action}</strong> ({a.targetType} #{a.targetId}) by {a.moderator?.name || "an administrator"} · {timeAgo(a.createdAt)}{a.note ? ` · ${a.note}` : ""}
              </li>
            ))}
          </ul>
        )}
      </section>

      <section className="modSection">
        <h2>Guardian verification</h2>
        <p className="modMuted">Review identity and parental authority using the operator's approved process.</p>
        <Link to="/guardian-reviews" className="modBack">Open guardian reviews →</Link>
      </section>
      <section className="modSection">
        <h2>Privacy and business information</h2>
        <p className="modMuted">Complete operator contacts and operational procedures before public launch.</p>
        <Link to="/legal/business" className="modBack">Business details →</Link>
      </section>
      <LegalLinks />
    </main>
  );
}
