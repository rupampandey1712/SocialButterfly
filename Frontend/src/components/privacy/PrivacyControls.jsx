import { useEffect, useState } from "react";
import { Link } from "react-router-dom";
import AnimatedModal from "../modal/AnimatedModal";
import { openPrivacyPreferences, savePrivacy, usePrivacy } from "../../utils/privacy";
import { usePrivacyConfig } from "./PrivacyProvider";
import "./privacy.css";

export function LegalLinks({ className = "" }) {
  return <nav className={`legalLinks ${className}`} aria-label="Policies and privacy">
    <Link to="/legal/privacy">Privacy</Link><Link to="/legal/terms">Terms</Link><Link to="/legal/refunds">Refunds</Link>
    <Link to="/legal/cookies">Cookies</Link><Link to="/legal/business">Business details</Link><Link to="/legal/accessibility">Accessibility</Link>
    <button type="button" onClick={openPrivacyPreferences}>Privacy choices</button>
  </nav>;
}

export function ExternalMediaNotice({ children, label = "external content" }) {
  const preferences = usePrivacy();
  const config = usePrivacyConfig();
  if (config.loaded && !config.isMinor && preferences.externalMedia) return children;
  return <div className="externalMediaNotice"><p>{config.isMinor ? "External GIFs and maps are unavailable for minor accounts." : `Loading ${label} contacts another provider and shares your IP address and browser information.`}</p>
    {!config.isMinor && <button type="button" className="igLinkButton" onClick={openPrivacyPreferences}>Review privacy choices</button>}</div>;
}

export default function PrivacyControls() {
  const preferences = usePrivacy();
  const config = usePrivacyConfig();
  const [manage, setManage] = useState(false);
  const [optional, setOptional] = useState(preferences.externalMedia);
  useEffect(() => {
    const open = () => { setOptional(preferences.externalMedia); setManage(true); };
    window.addEventListener("privacy:open", open);
    return () => window.removeEventListener("privacy:open", open);
  }, [preferences.externalMedia]);
  const save = (value) => { savePrivacy(value && !config.isMinor); setManage(false); };
  return <>
    <button type="button" className="privacyLauncher" onClick={openPrivacyPreferences} aria-label="Open privacy choices">Privacy choices</button>
    {!preferences.decided && !manage && <section className="cookieBanner" role="region" aria-label="Cookie and external media choices">
      <div><h2>Your privacy, your choice</h2><p>We use essential sign-in and security storage. Optional GIPHY GIFs and Google Maps contact external providers only with your permission. <Link to="/legal/cookies">Read the cookie policy</Link>.</p></div>
      <div className="privacyActions"><button type="button" onClick={() => save(false)}>Reject optional</button><button type="button" onClick={() => setManage(true)}>Manage choices</button><button type="button" onClick={() => save(true)} disabled={!config.loaded || config.isMinor}>Accept optional</button></div>
    </section>}
    {manage && <AnimatedModal onClose={() => setManage(false)} className="privacyDialog" label="Privacy choices">
      <h2>Privacy choices</h2><p>Rejecting optional content does not prevent you from using your account.</p>
      <div className="privacyChoice"><strong>Essential security and preferences</strong><span>Always on</span><p>Session and CSRF cookies, your theme, and this privacy choice. These do not enable advertising.</p></div>
      <label className="privacyChoice"><span><strong>External GIFs and maps</strong><input type="checkbox" checked={optional && !config.isMinor} disabled={config.isMinor || !config.loaded} onChange={(e) => setOptional(e.target.checked)} /></span><p>Allow GIPHY and Google Maps requests, including IP address, browser details and searches you submit. Those providers may use their own cookies. {config.isMinor && "Unavailable for minor accounts."}</p></label>
      <p>We have no advertising or marketing analytics integration. Withdrawing permission stops future embedded requests; it cannot remove records already held by a provider.</p>
      <Link to="/legal/privacy">Privacy policy</Link>
      <div className="privacyActions"><button type="button" onClick={() => save(false)}>Reject optional</button><button type="button" onClick={() => save(optional)}>Save choices</button></div>
    </AnimatedModal>}
  </>;
}
