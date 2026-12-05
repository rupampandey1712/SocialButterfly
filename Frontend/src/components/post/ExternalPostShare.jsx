import { useEffect, useRef, useState } from "react";
import WhatsApp from "@mui/icons-material/WhatsApp";
import MailOutlineRounded from "@mui/icons-material/MailOutlineRounded";
import BluetoothRounded from "@mui/icons-material/BluetoothRounded";
import IosShareRounded from "@mui/icons-material/IosShareRounded";
import { getExternalPostLinks, isLocalPostLink, savePostLinkFile, sharePostNearby, sharePostToDevice, supportsDeviceSharing } from "../../utils/sharing";
import { isSubmitKey } from "../../utils/keyboard";

export default function ExternalPostShare({ post, note, disabled }) {
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState("");
  const [showDownload, setShowDownload] = useState(false);
  const sharing = useRef(false);
  const mounted = useRef(true);
  useEffect(() => { mounted.current = true; return () => { mounted.current = false; }; }, []);
  const links = getExternalPostLinks(post, note);
  const blocked = disabled || busy;
  const nativeSharing = supportsDeviceSharing();
  const downloadNotice = "Download started. Send the text file using your device’s Bluetooth or nearby-sharing option.";

  const share = async (nearby) => {
    if (disabled || sharing.current) return;
    sharing.current = true; setBusy(true); setNotice(""); setShowDownload(false);
    try {
      const result = nearby ? await sharePostNearby(post, note) : await sharePostToDevice(post, note);
      if (mounted.current && result === "download") setNotice(downloadNotice);
    } catch (error) {
      if (mounted.current && nearby && error?.name === "AbortError") setShowDownload(true);
      if (mounted.current && error?.name !== "AbortError") {
        setNotice("Couldn't open device sharing. You can save a link file, copy the link, or use WhatsApp or email.");
        setShowDownload(true);
      }
    } finally {
      sharing.current = false;
      if (mounted.current) setBusy(false);
    }
  };

  return <section className="shareExternal" aria-label="Share outside SocialButterfly" onKeyDown={(event) => {
    if (isSubmitKey(event)) event.stopPropagation();
  }}>
    <h3>Share a link</h3>
    <div className="shareExternalActions">
      <a href={links.whatsapp} target="_blank" rel="noopener noreferrer" className="shareDestination" data-channel="whatsapp" aria-disabled={blocked || undefined} tabIndex={blocked ? -1 : undefined} onClick={(event) => { if (blocked) event.preventDefault(); }}><span className="shareDestinationIcon"><WhatsApp /></span><span>WhatsApp</span></a>
      <a href={links.email} className="shareDestination" aria-disabled={blocked || undefined} tabIndex={blocked ? -1 : undefined} onClick={(event) => { if (blocked) event.preventDefault(); }}><span className="shareDestinationIcon"><MailOutlineRounded /></span><span>Email</span></a>
      <button type="button" className="shareDestination" data-channel="nearby" disabled={blocked} onClick={() => share(true)}><span className="shareDestinationIcon"><BluetoothRounded /></span><span>Bluetooth / nearby</span></button>
      <button type="button" className="shareDestination" disabled={blocked || !nativeSharing} title={nativeSharing ? "Choose an app on your device" : "Device sharing isn't available in this browser"} onClick={() => share(false)}><span className="shareDestinationIcon"><IosShareRounded /></span><span>More apps</span></button>
    </div>
    <p className="shareExternalHint">Bluetooth and nearby options depend on your device. {nativeSharing ? "More apps opens your device’s share menu." : "Use a link file when device sharing isn’t available."}</p>
    {isLocalPostLink() && <p className="shareLocalHint">This is a local link. Friends on other devices will need a publicly hosted app link.</p>}
    {notice && <p className="shareExternalNotice" role="status">{notice}</p>}
    {showDownload && <button type="button" className="igLinkButton shareDownload" disabled={blocked} onClick={() => {
      try { savePostLinkFile(post, note); setNotice(downloadNotice); setShowDownload(false); }
      catch { setNotice("Couldn't download the link file. Use Copy link instead."); }
    }}>Save link file</button>}
  </section>;
}
