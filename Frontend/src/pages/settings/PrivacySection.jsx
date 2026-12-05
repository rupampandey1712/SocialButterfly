import { useState } from "react";
import { Link } from "react-router-dom";
import axios from "axios";
import { getApiUrl } from "../../utils/api";
import { apiError } from "../../utils/account";
import { clearSession } from "../../utils/session";
import { openPrivacyPreferences } from "../../utils/privacy";
import { LegalLinks } from "../../components/privacy/PrivacyControls";

export default function PrivacySection() {
  const [password, setPassword] = useState(""); const [confirmation, setConfirmation] = useState("");
  const [deleting, setDeleting] = useState(false); const [busy, setBusy] = useState(false); const [error, setError] = useState("");
  const perform = async (action) => {
    setError(""); setBusy(true);
    try {
      const response = await axios.post(getApiUrl(`/api/privacy/me/${action}`), { password, ...(action === "delete" ? { confirmation } : {}) }, action === "export" ? { responseType: "blob" } : {});
      if (action === "delete") { clearSession(); window.location.assign("/login?account=deleted"); return; }
      const url = URL.createObjectURL(response.data); const link = document.createElement("a"); link.href = url; link.download = "socialbutterfly-account.json"; link.click(); setTimeout(() => URL.revokeObjectURL(url), 30000);
      setPassword("");
    } catch (err) {
      if (err?.response?.data instanceof Blob) { try { setError(await err.response.data.text()); } catch { setError("We couldn't download your information."); } }
      else setError(apiError(err, "We couldn't complete this request."));
    } finally { setBusy(false); }
  };
  return <section><h2>Privacy &amp; data</h2><p>Manage your information and the external services your browser contacts.</p>
    <button type="button" className="igLinkButton" onClick={openPrivacyPreferences}>Manage cookies and external media</button>
    <div className="guardianReview"><h3>Your account information</h3><p>Download your profile and the content you submitted. Your password hash, verification codes and other people's private account details are excluded.</p>
      <label className="privacyFormLabel">Current password<input type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} /></label>
      <button type="button" className="igButton" disabled={busy || !password} onClick={() => perform("export")}>Download my information</button>
    </div>
    <div className="guardianReview"><h3>Delete your account</h3><p>This permanently removes your profile, posts, comments, stories, connections and conversations involving your account from the application. Sessions are revoked immediately. Registration details are retained separately for 180 days, subject to legal holds. Open complaints and moderation evidence follow the privacy policy. Stored media cleanup retries if storage is unavailable. Recipient downloads, backups, AI caches and provider records follow the retention process in the <Link to="/legal/privacy">Privacy Policy</Link>.</p>
      {!deleting ? <button type="button" className="igLinkButton privacyDanger" onClick={() => setDeleting(true)}>Delete my account</button> : <>
        <label className="privacyFormLabel">Type DELETE to confirm<input autoComplete="off" value={confirmation} onChange={(e) => setConfirmation(e.target.value)} /></label>
        <div className="privacyActions"><button type="button" disabled={busy} onClick={() => { setDeleting(false); setConfirmation(""); }}>Keep my account</button><button type="button" className="privacyDanger" disabled={busy || confirmation !== "DELETE" || !password} onClick={() => perform("delete")}>Permanently delete account</button></div>
      </>}
    </div>
    {error && <p role="alert">{error}</p>}
    <p>Notification preferences let you turn off optional in-app alerts. We currently send verification and security emails only; there is no marketing mailing list to unsubscribe from.</p><LegalLinks />
  </section>;
}
