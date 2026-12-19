// Opens a file URL (report/export) in a new tab so the auth cookie is sent.
window.rdrsOpen = (url) => window.open(url, '_blank');

// Saves the light/dark choice (read by the server on the next page load) and applies it to <html>.
window.rdrsSetTheme = (mode) => {
    document.cookie = `rdrs-theme=${mode}; path=/; max-age=31536000; samesite=lax`;
    document.documentElement.classList.toggle('dark', mode === 'dark');
};
