// Opens a file URL (report/export) in a new tab so the auth cookie is sent.
window.rdrsOpen = (url) => window.open(url, '_blank');

// Saves the light/dark choice (read by the server on the next page load) and applies it to <html>.
window.rdrsSetTheme = (mode) => {
    document.cookie = `rdrs-theme=${mode}; path=/; max-age=31536000; samesite=lax`;
    document.documentElement.classList.toggle('dark', mode === 'dark');
};

// Receives a file built on the server (list exports). PDFs open in a new tab; others download.
window.rdrsDownload = async (fileName, contentType, streamRef, open) => {
    const buf = await streamRef.arrayBuffer();
    const url = URL.createObjectURL(new Blob([buf], { type: contentType }));
    if (!open || !window.open(url, '_blank')) {
        const a = document.createElement('a');
        a.href = url; a.download = fileName;
        document.body.appendChild(a); a.click(); a.remove();
    }
    setTimeout(() => URL.revokeObjectURL(url), 60000);
};
