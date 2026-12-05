import { useEffect, useState } from "react";
import axios from "axios";
import { getApiUrl } from "../../utils/api";
import { apiError } from "../../utils/account";
import { usePrivacyConfig } from "../../components/privacy/PrivacyProvider";

export default function GuardianReviews() {
  const config = usePrivacyConfig();
  const [items, setItems] = useState([]); const [error, setError] = useState("");
  const load = () => axios.get(getApiUrl("/api/privacy/guardian/reviews")).then(({ data }) => setItems(data)).catch((e) => setError(apiError(e)));
  useEffect(() => { load(); }, []);
  return <main className="legalPage" id="main-content"><h1>Guardian verification reviews</h1>
    <p>Use the operator's approved procedure to verify an identifiable adult and parental authority before approving. Email verification and declarations alone are insufficient. Keep evidence in the approved secure system; record only an opaque reference here.</p>
    {!config.guardianVerificationEnabled && <p className="policyIncomplete">Approvals are locked. Configure the operator contacts and a documented guardian verification procedure first.</p>}
    {error && <p role="alert">{error}</p>}
    {!items.length && <p>No pending email-verified requests.</p>}
    {items.map((item) => <ReviewItem key={item.id} item={item} enabled={config.guardianVerificationEnabled} onApproved={load} />)}
  </main>;
}
function ReviewItem({ item, enabled, onApproved }) {
  const [reference, setReference] = useState(""); const [verified, setVerified] = useState(false); const [busy, setBusy] = useState(false); const [error, setError] = useState("");
  return <form className="guardianReview" onSubmit={async (e) => {
    e.preventDefault(); setBusy(true); setError("");
    try { await axios.post(getApiUrl(`/api/privacy/guardian/${item.id}/review`), { adultAndAuthorityVerified: verified, verificationReference: reference }); await onApproved(); }
    catch (err) { setError(apiError(err)); } finally { setBusy(false); }
  }}><h2>{item.guardianName}</h2><p>{item.guardianEmail}</p>
    <label className="privacyFormLabel">Verification evidence reference<input required maxLength={200} value={reference} onChange={(e) => setReference(e.target.value)} placeholder="Opaque reference — no identity numbers" /></label>
    <label className="consentCheck"><input type="checkbox" checked={verified} onChange={(e) => setVerified(e.target.checked)} /><span>I verified adult identity and parental authority using the approved procedure.</span></label>
    <button className="igButton" type="submit" disabled={busy || !enabled || !verified || !reference.trim()}>Approve verified guardian</button>{error && <p role="alert">{error}</p>}
  </form>;
}
