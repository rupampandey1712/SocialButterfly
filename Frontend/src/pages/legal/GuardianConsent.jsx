import { useState } from "react";
import { Link } from "react-router-dom";
import axios from "axios";
import { getApiUrl } from "../../utils/api";
import { POLICY_VERSION } from "../../utils/privacy";
import { apiError } from "../../utils/account";
import { LegalLinks } from "../../components/privacy/PrivacyControls";
import { usePrivacyConfig } from "../../components/privacy/PrivacyProvider";

export default function GuardianConsent() {
  const config = usePrivacyConfig();
  const [name, setName] = useState(""); const [email, setEmail] = useState("");
  const [acknowledged, setAcknowledged] = useState(false); const [adult, setAdult] = useState(false);
  const [id, setId] = useState(""); const [code, setCode] = useState(""); const [token, setToken] = useState("");
  const [status, setStatus] = useState(null); const [childEmail, setChildEmail] = useState(""); const [birthday, setBirthday] = useState("");
  const [consent, setConsent] = useState(false); const [grant, setGrant] = useState("");
  const [busy, setBusy] = useState(false); const [error, setError] = useState("");
  const headers = { "X-Guardian-Token": token };
  const run = async (action) => { setBusy(true); setError(""); try { await action(); } catch (e) { setError(apiError(e, "We couldn't complete this request. Please try again.")); } finally { setBusy(false); } };
  const load = async (privateToken = token) => { const result = await axios.get(getApiUrl(`/api/privacy/guardian/${id}`), { headers: { "X-Guardian-Token": privateToken } }); setStatus(result.data); };
  const submit = (e, action) => { e.preventDefault(); run(action); };
  return <main className="legalPage" id="main-content" tabIndex={-1}>
    <header><Link to="/register">Back to sign up</Link><Link to="/legal/privacy">Privacy policy</Link></header>
    <h1>Guardian consent</h1><p>A parent or lawful guardian must start this process for a member aged 13–17. We verify the adult first, then request the child's account email and birthday. Do not upload identity documents to posts or messages.</p>
    {!config.guardianVerificationEnabled && <p className="policyIncomplete">Guardian identity verification is not configured by the operator yet. You may verify your guardian email, but a child cannot register until the operator establishes its verification procedure and approves the request.</p>}
    {!token && !id && <form onSubmit={(e) => submit(e, async () => {
      const { data } = await axios.post(getApiUrl("/api/privacy/guardian/request"), { name, email, adultGuardianDeclaration: adult, acknowledgePrivacy: acknowledged, policyVersion: POLICY_VERSION }); setId(data.id);
    })}>
      <label className="privacyFormLabel">Guardian's name<input required maxLength={80} autoComplete="name" value={name} onChange={(e) => setName(e.target.value)} /></label>
      <label className="privacyFormLabel">Guardian's email<input required type="email" autoComplete="email" maxLength={254} value={email} onChange={(e) => setEmail(e.target.value)} /></label>
      <label className="consentCheck"><input type="checkbox" checked={adult} onChange={(e) => setAdult(e.target.checked)} /><span>I am at least 18 and am the parent or lawful guardian. I understand my identity and authority must be verified.</span></label>
      <label className="consentCheck"><input type="checkbox" checked={acknowledged} onChange={(e) => setAcknowledged(e.target.checked)} /><span>I have read the <Link to="/legal/privacy" target="_blank" rel="noopener">Privacy Policy</Link> and request processing of my contact information for guardian verification.</span></label>
      <button className="igButton" disabled={busy || !adult || !acknowledged} type="submit">Send guardian email code</button>
      <p className="policyMeta">Returning guardians can use the same email to recover access to their consent and withdraw it.</p>
    </form>}
    {id && !token && <form onSubmit={(e) => submit(e, async () => {
      const { data } = await axios.post(getApiUrl("/api/privacy/guardian/verify"), { id, code }); setToken(data.token); await load(data.token);
    })}>
      <label className="privacyFormLabel">Email verification code<input autoFocus required inputMode="numeric" autoComplete="one-time-code" pattern="[0-9]{6}" maxLength={6} value={code} onChange={(e) => setCode(e.target.value.replace(/\D/g, ""))} /></label>
      <button className="igButton" type="submit" disabled={busy || code.length !== 6}>Verify email</button>
      <p><button type="button" className="igLinkButton" onClick={() => { setId(""); setCode(""); }}>Request a new code</button></p>
    </form>}
    {token && status && <>
      <h2>{status.revoked ? "Consent withdrawn" : status.registered ? "Consent is active for the account" : status.adultVerified ? "Guardian verified" : "Awaiting guardian verification"}</h2>
      {!status.adultVerified && !status.revoked && <p>Email ownership is confirmed. The operator must separately verify adult identity and parental authority through its approved process. Approval is not automatic. Use the contact in <Link to="/legal/business">Business details</Link> for the secure next step.</p>}
      <button type="button" className="igLinkButton" disabled={busy} onClick={() => run(() => load())}>Refresh status</button>
      {status.adultVerified && !status.registered && !status.revoked && !grant && <form onSubmit={(e) => submit(e, async () => {
        const { data } = await axios.post(getApiUrl(`/api/privacy/guardian/${id}/consent`), { email: childEmail, birthday, consent, policyVersion: POLICY_VERSION }, { headers }); setGrant(data.grant); await load();
      })}>
        <label className="privacyFormLabel">Child's account email<input type="email" required maxLength={254} value={childEmail} onChange={(e) => setChildEmail(e.target.value)} /></label>
        <label className="privacyFormLabel">Child's birthday<input type="date" required value={birthday} onChange={(e) => setBirthday(e.target.value)} /></label>
        <label className="consentCheck"><input type="checkbox" checked={consent} onChange={(e) => setConsent(e.target.checked)} /><span>I have read the current <Link to="/legal/privacy" target="_blank" rel="noopener">Privacy Policy</Link> and <Link to="/legal/terms" target="_blank" rel="noopener">Terms</Link>. I consent to processing the child's account details, content and messages to provide this social service. I understand profiles and posts can be seen and shared by other members, and can withdraw this permission here.</span></label>
        <button className="igButton" type="submit" disabled={busy || !consent}>Give consent and create permission code</button>
      </form>}
      {grant && <div><h2>Registration permission</h2><p>Give this code to the child for registration using the same email and birthday. It expires in 7 days and works once. Keep it private.</p><code className="privacyGrant">{grant}</code><p><Link to="/register">Continue to sign up</Link></p></div>}
      {!status.revoked && status.consentGiven && <div className="guardianReview"><h2>Withdraw guardian consent</h2><p>Withdrawing locks the associated account while the child remains under 18. It does not by itself erase account data. Contact the privacy contact for assisted erasure.</p><button type="button" className="igButton privacyDanger" disabled={busy} onClick={() => run(async () => { await axios.post(getApiUrl(`/api/privacy/guardian/${id}/revoke`), {}, { headers }); setGrant(""); await load(); })}>Withdraw consent and lock account</button></div>}
    </>}
    {error && <p role="alert">{error}</p>}
    <footer><LegalLinks /></footer>
  </main>;
}
