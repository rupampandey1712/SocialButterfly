import { useEffect, useRef, useState } from "react";
import axios from "axios";
import { getApiUrl } from "../../utils/api";
import { showToast } from "../toast/Toaster";

export const attachmentAccept = "image/jpeg,image/png,image/gif,image/webp,image/avif,video/mp4,video/webm,video/quicktime,.m4v,.ogv,audio/*";
const types = {
  jpg: ["image", "image/jpeg"], jpeg: ["image", "image/jpeg"], png: ["image", "image/png"], gif: ["gif", "image/gif"], webp: ["image", "image/webp"], avif: ["image", "image/avif"],
  mp4: ["video", "video/mp4"], webm: ["video", "video/webm"], mov: ["video", "video/quicktime"], m4v: ["video", "video/mp4"], ogv: ["video", "video/ogg"],
  mp3: ["audio", "audio/mpeg"], m4a: ["audio", "audio/mp4"], aac: ["audio", "audio/aac"], wav: ["audio", "audio/wav"], ogg: ["audio", "audio/ogg"], oga: ["audio", "audio/ogg"], opus: ["audio", "audio/ogg"], flac: ["audio", "audio/flac"], weba: ["audio", "audio/webm"],
};
export const attachmentType = (file) => types[file?.name?.split(".").pop().toLowerCase()]?.[0];
export const messagePreview = (message) => message?.content || ({ image: "Photo", gif: "GIF", video: "Video", audio: "Audio message" }[message?.attachment?.type]) || "Message";

export default function useAttachment() {
  const [file, setFile] = useState(null);
  const [preview, setPreview] = useState(null);
  const [progress, setProgress] = useState(null);
  const cached = useRef(null);
  useEffect(() => {
    if (!file) { setPreview(null); return; }
    const url = URL.createObjectURL(file);
    setPreview({ url, name: file.name, type: attachmentType(file) });
    return () => URL.revokeObjectURL(url);
  }, [file]);
  const clear = () => { cached.current = null; setFile(null); setProgress(null); };
  const remove = () => {
    if (cached.current?.asset?.id) axios.delete(getApiUrl(`/api/Media/${cached.current.asset.id}`)).catch(() => {});
    clear();
  };
  const select = (next) => {
    if (!next) return;
    if (!attachmentType(next)) { showToast("Choose an image, GIF, video, or audio file."); return; }
    if (!next.size || next.size > 50 * 1024 * 1024) { showToast("Attachments must be between 1 byte and 50 MB."); return; }
    remove(); setFile(next);
  };
  const upload = async () => {
    if (!file) return null;
    if (cached.current?.file === file) return cached.current.asset;
    setProgress(0);
    const body = new FormData();
    const mime = types[file.name.split(".").pop().toLowerCase()][1];
    body.append("file", file.type ? file : new File([file], file.name, { type: mime }));
    try {
      const { data } = await axios.post(getApiUrl("/api/Media"), body, {
        onUploadProgress: (event) => event.total && setProgress(event.loaded / event.total),
      });
      cached.current = { file, asset: data }; setProgress(1);
      return data;
    } catch (error) { setProgress(null); throw error; }
  };
  return { file, preview, progress, select, remove, clear, upload };
}
