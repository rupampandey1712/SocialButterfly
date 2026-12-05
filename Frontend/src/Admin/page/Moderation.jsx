import { useCallback, useEffect, useState } from "react";
import { Link, useParams, useSearchParams } from "react-router-dom";
import { showToast } from "../../components/toast/Toaster";
import { apiError } from "../../utils/account";
import { DEFAULT_AVATAR, getPublicImageUrl } from "../../utils/image";
import { getMediaType } from "../../utils/media";
import { timeAgo } from "../../utils/time";
import {
  ACTION_LABELS, REASON_LABELS, fetchAdminUser, fetchAdminUsers, fetchReports, resolveReport, setPostHidden, setSuspended,
} from "../../utils/moderation";
import "../moderation.css";

const Avatar = ({ src, size = 36 }) => (
  <img className="modAvatar" width={size} height={size} src={getPublicImageUrl(src)} alt="" onError={(e) => { e.currentTarget.src = DEFAULT_AVATAR; }} />
);

const Person = ({ person, label }) => person ? (
  <Link to={`/users/${person.id}`} className="modPerson">
    <Avatar src={person.imagePath} size={28} />
    <span><small>{label}</small><strong>{person.name || "Member"}</strong>{person.isSuspended && <em className="modChip isDanger">Suspended</em>}</span>
  </Link>
) : <span className="modPerson"><span><small>{label}</small><strong>Unknown</strong></span></span>;

function Media({ path }) {
  if (!path) return null;
  const type = getMediaType(path);
  const url = getPublicImageUrl(path, "");
  if (type === "image") return <img className="modMedia" src={url} alt="Reported media" loading="lazy" />;
  if (type === "video") return <video className="modMedia" src={url} controls preload="metadata" />;
  if (type === "audio") return <audio src={url} controls preload="none" />;
  return null;
}

// ------------------------------------------------------------------ reports queue

const statusTabs = ["Open", "Actioned", "Dismissed", "All"];

function ReportCard({ report, onResolved }) {
  const [note, setNote] = useState("");
  const [busy, setBusy] = useState(false);
  const [confirming, setConfirming] = useState(null);
  const open = report.status === "Open";
  const act = async (action) => {
    // Destructive actions take two clicks: the first arms the button, the second applies it.
    if (action !== "Dismiss" && confirming !== action) { setConfirming(action); return; }
    setConfirming(null);
    setBusy(true);
    try {
      onResolved(await resolveReport(report.id, action, note));
      showToast(action === "Dismiss" ? "Report dismissed" : "Action applied");
    } catch (err) {
      showToast(apiError(err, "Couldn't resolve this report"));
    } finally {
      setBusy(false);
    }
  };
  return (
    <article className={`modCard ${open ? "" : "isClosed"}`}>
      <header className="modCardHeader">
        <span className="modChip">{report.targetType}</span>
        <span className="modChip isReason">{REASON_LABELS[report.reason] || report.reason}</span>
        {report.openReportsOnTarget > 1 && <span className="modChip isDanger">{report.openReportsOnTarget} open reports</span>}
        {report.contentRemoved && <span className="modChip">Content removed</span>}
        {report.reviewDueAt && <span className="modChip">Review by {new Date(report.reviewDueAt).toLocaleString()}</span>}
        <time dateTime={report.createdAt}>{timeAgo(report.createdAt)}</time>
      </header>
      <div className="modPeople">
        <Person person={report.targetUser} label="Reported" />
        <Person person={report.reporter} label="Reported by" />
      </div>
      {report.contentSnapshot && <blockquote className="modSnapshot">{report.contentSnapshot}</blockquote>}
      <Media path={report.mediaSnapshot} />
      {report.details && <p className="modDetails"><strong>Reporter's note:</strong> {report.details}</p>}
      {open ? (
        <>
          <label className="modNote">Decision note (optional, kept in the audit log)
            <input value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} placeholder="e.g. Violates hate speech rules" />
          </label>
          <div className="modActions">
            {report.targetType !== "User" && !report.contentRemoved && (
              <button type="button" className="modButton isDanger" disabled={busy} onClick={() => act("RemoveContent")}>{confirming === "RemoveContent" ? "Click again to confirm" : <>Remove {report.targetType.toLowerCase()}</>}</button>
            )}
            {report.targetUser && !report.targetUser.isSuspended && (
              <button type="button" className="modButton isDanger" disabled={busy} onClick={() => act("SuspendUser")}>{confirming === "SuspendUser" ? "Click again to confirm" : <>Suspend account</>}</button>
            )}
            {report.targetType !== "User" && !report.contentRemoved && report.targetUser && !report.targetUser.isSuspended && (
              <button type="button" className="modButton isDanger" disabled={busy} onClick={() => act("RemoveAndSuspend")}>{confirming === "RemoveAndSuspend" ? "Click again to confirm" : <>Remove &amp; suspend</>}</button>
            )}
            <button type="button" className="modButton" disabled={busy} onClick={() => act("Dismiss")}>Dismiss</button>
          </div>
        </>
      ) : (
        <p className="modResolution">{report.status} {report.resolvedAt && timeAgo(report.resolvedAt)}{report.resolutionNote ? ` · ${report.resolutionNote}` : ""}</p>
      )}
    </article>
  );
}

export function Reports() {
  const [status, setStatus] = useState("Open");
  const [reports, setReports] = useState(null);
  const [error, setError] = useState("");
  const load = useCallback(() => {
    setReports(null);
    fetchReports(status).then(setReports).catch(() => { setReports([]); setError("Reports are unavailable."); });
  }, [status]);
  useEffect(load, [load]);

  return (
    <main className="modPage" id="main-content">
      <header className="modPageHeader">
        <div><p className="modKicker">Moderation</p><h1>Reports</h1></div>
        <p>Review what members reported. Removed content stays visible to administrators and can be restored from the account page.</p>
      </header>
      <div className="modTabs" role="tablist" aria-label="Report status">
        {statusTabs.map((tab) => (
          <button key={tab} type="button" role="tab" aria-selected={status === tab} className={status === tab ? "isActive" : ""} onClick={() => setStatus(tab)}>{tab}</button>
        ))}
      </div>
      {error && <p role="alert" className="modError">{error}</p>}
      {reports === null ? <div className="igSpinner" /> : reports.length === 0 ? (
        <div className="modEmpty"><h2>{status === "Open" ? "All caught up" : "Nothing here"}</h2><p>{status === "Open" ? "There are no open reports." : "No reports with this status."}</p></div>
      ) : (
        <div className="modList">
          {reports.map((report) => (
            <ReportCard key={report.id} report={report} onResolved={(updated) => setReports((list) =>
              status === "Open" ? list.filter((r) => r.id !== updated.id && !(r.targetType === updated.targetType && r.targetId === updated.targetId && updated.status === "Actioned" && r.status === "Open"))
                : list.map((r) => (r.id === updated.id ? updated : r)))} />
          ))}
        </div>
      )}
    </main>
  );
}

// ------------------------------------------------------------------ accounts

const filters = [["all", "All"], ["reported", "Reported"], ["suspended", "Suspended"], ["private", "Private"]];

export function Users() {
  const [params, setParams] = useSearchParams();
  const [q, setQ] = useState("");
  const filter = filters.some(([key]) => key === params.get("filter")) ? params.get("filter") : "all";
  const setFilter = (key) => setParams(key === "all" ? {} : { filter: key }, { replace: true });
  const [users, setUsers] = useState(null);
  useEffect(() => {
    const timer = setTimeout(() => fetchAdminUsers({ q, filter }).then(setUsers).catch(() => setUsers([])), 250);
    return () => clearTimeout(timer);
  }, [q, filter]);

  return (
    <main className="modPage" id="main-content">
      <header className="modPageHeader">
        <div><p className="modKicker">Moderation</p><h1>Accounts</h1></div>
        <p>Every account, including private ones. Accounts with open reports are listed first.</p>
      </header>
      <div className="modToolbar">
        <input type="search" className="modSearch" placeholder="Search name, @username or email" aria-label="Search accounts" value={q} onChange={(e) => setQ(e.target.value)} />
        <div className="modTabs" role="tablist" aria-label="Filter accounts">
          {filters.map(([key, label]) => (
            <button key={key} type="button" role="tab" aria-selected={filter === key} className={filter === key ? "isActive" : ""} onClick={() => setFilter(key)}>{label}</button>
          ))}
        </div>
      </div>
      {users === null ? <div className="igSpinner" /> : users.length === 0 ? (
        <div className="modEmpty"><h2>No accounts found</h2></div>
      ) : (
        <div className="modTableWrap">
          <table className="modTable">
            <thead><tr><th>Account</th><th>Email</th><th>Status</th><th>Posts</th><th>Open reports</th></tr></thead>
            <tbody>
              {users.map((u) => (
                <tr key={u.id}>
                  <td><Link to={`/users/${u.id}`} className="modPerson"><Avatar src={u.imagePath} /><span><strong>{u.name || "Member"}</strong><small>{u.username ? `@${u.username}` : `#${u.id}`}</small></span></Link></td>
                  <td className="modMuted">{u.email || "—"}</td>
                  <td><div className="modChips">
                    {u.role === "Admin" && <span className="modChip">Admin</span>}
                    {u.isSuspended && <span className="modChip isDanger">Suspended</span>}
                    {u.isPrivate && <span className="modChip">Private</span>}
                    {!u.emailConfirmed && <span className="modChip">Email unconfirmed</span>}
                  </div></td>
                  <td>{u.postCount}</td>
                  <td>{u.openReportCount > 0 ? <span className="modChip isDanger">{u.openReportCount}</span> : "0"}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </main>
  );
}

const Field = ({ label, value }) => <div><dt>{label}</dt><dd>{value || "—"}</dd></div>;

export function UserDetail() {
  const { userId } = useParams();
  const [user, setUser] = useState(null);
  const [error, setError] = useState("");
  const [reason, setReason] = useState("");
  const [busy, setBusy] = useState(false);
  const load = useCallback(() => {
    fetchAdminUser(userId).then(setUser).catch((err) => setError(apiError(err, "This account can't be loaded.")));
  }, [userId]);
  useEffect(load, [load]);

  const run = async (fn, message) => {
    setBusy(true);
    try { await fn(); showToast(message); setReason(""); load(); }
    catch (err) { showToast(apiError(err, "That didn't work. Try again.")); }
    finally { setBusy(false); }
  };

  if (error) return <main className="modPage" id="main-content"><p role="alert" className="modError">{error}</p><Link to="/users">Back to accounts</Link></main>;
  if (!user) return <main className="modPage" id="main-content"><div className="igSpinner" /></main>;
  const suspended = Boolean(user.suspendedAt);

  return (
    <main className="modPage" id="main-content">
      <Link to="/users" className="modBack">← Accounts</Link>
      <header className="modProfile">
        <Avatar src={user.imagePath} size={84} />
        <div>
          <h1>{user.name || "Member"}</h1>
          <p className="modMuted">{user.username ? `@${user.username} · ` : ""}#{user.id}</p>
          <div className="modChips">
            {user.role === "Admin" && <span className="modChip">Admin</span>}
            {user.isPrivate && <span className="modChip">Private account</span>}
            {suspended && <span className="modChip isDanger">Suspended {timeAgo(user.suspendedAt)}</span>}
          </div>
          {user.information && <p className="modBio">{user.information}</p>}
        </div>
      </header>

      <section className="modSection">
        <h2>Account details</h2>
        <dl className="modFields">
          <Field label="Email" value={user.email && `${user.email}${user.emailConfirmed ? " (confirmed)" : " (unconfirmed)"}`} />
          <Field label="Phone" value={user.phoneNumber} />
          <Field label="Birthday" value={user.dob && new Date(user.dob).toLocaleDateString()} />
          <Field label="Terms accepted" value={user.termsAcceptedAt && `${new Date(user.termsAcceptedAt).toLocaleDateString()} (v${user.acceptedPolicyVersion})`} />
          <Field label="Followers / following" value={`${user.followersCount} / ${user.followingCount}`} />
          <Field label="Friends" value={String(user.friendsCount)} />
          <Field label="Blocked by" value={`${user.blockedByCount} member${user.blockedByCount === 1 ? "" : "s"}`} />
          {suspended && <Field label="Suspension reason" value={user.suspensionReason} />}
        </dl>
        <p className="modMuted modFine">Private messages are not shown here. Messages appear only when a recipient reports one.</p>
      </section>

      {user.role !== "Admin" && (
        <section className="modSection">
          <h2>{suspended ? "Lift suspension" : "Suspend account"}</h2>
          <p className="modMuted">{suspended ? "The member can sign in again and their content becomes visible." : "Signs the member out everywhere, blocks sign-in and hides their content from everyone except administrators."}</p>
          <div className="modInline">
            <input className="modSearch" value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} placeholder={suspended ? "Note (optional)" : "Reason (shown to administrators)"} aria-label="Reason" />
            <button type="button" className={`modButton ${suspended ? "" : "isDanger"}`} disabled={busy || (!suspended && !reason.trim())}
              onClick={() => run(() => setSuspended(user.id, !suspended, reason), suspended ? "Suspension lifted" : "Account suspended")}>
              {suspended ? "Lift suspension" : "Suspend"}
            </button>
          </div>
        </section>
      )}

      <section className="modSection">
        <h2>Posts <span className="modMuted">({user.posts.length})</span></h2>
        {user.posts.length === 0 ? <p className="modMuted">No posts.</p> : (
          <div className="modPosts">
            {user.posts.map((post) => (
              <figure key={post.id} className={`modPost ${post.isHidden ? "isHidden" : ""}`}>
                {post.imagePath ? <Media path={post.imagePath} /> : <p className="modPostText">{post.description}</p>}
                <figcaption>
                  {post.imagePath && post.description && <span className="modPostCaption">{post.description}</span>}
                  <span className="modMuted">{timeAgo(post.createdAt)} · {post.likeCount} likes · {post.commentCount} comments</span>
                  {post.isHidden && <span className="modChip isDanger">Removed</span>}
                  <button type="button" className={`modButton ${post.isHidden ? "" : "isDanger"}`} disabled={busy}
                    onClick={() => run(() => setPostHidden(post.id, !post.isHidden, null), post.isHidden ? "Post restored" : "Post removed")}>
                    {post.isHidden ? "Restore" : "Remove"}
                  </button>
                </figcaption>
              </figure>
            ))}
          </div>
        )}
      </section>

      <section className="modSection">
        <h2>Reports about this account</h2>
        {user.reportsAgainst.length === 0 ? <p className="modMuted">No reports.</p> : (
          <ul className="modHistory">
            {user.reportsAgainst.map((r) => (
              <li key={r.id}><span className="modChip">{r.targetType}</span> <strong>{REASON_LABELS[r.reason] || r.reason}</strong> · {r.status} · {timeAgo(r.createdAt)}{r.contentSnapshot ? <q>{r.contentSnapshot}</q> : null}</li>
            ))}
          </ul>
        )}
      </section>

      <section className="modSection">
        <h2>Moderation history</h2>
        {user.history.length === 0 ? <p className="modMuted">No actions yet.</p> : (
          <ul className="modHistory">
            {user.history.map((a) => (
              <li key={a.id}><strong>{ACTION_LABELS[a.action] || a.action}</strong> by {a.moderator?.name || "an administrator"} · {timeAgo(a.createdAt)}{a.note ? ` · ${a.note}` : ""}</li>
            ))}
          </ul>
        )}
      </section>
    </main>
  );
}
