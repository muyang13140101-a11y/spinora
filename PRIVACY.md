# Privacy Policy (隐私声明)

Spinora is a free, open-source, non-commercial desktop music visualizer and music gift box client.

## Data Collection & Transmission

- **No unsolicited telemetry or tracking**: Spinora does **not** collect, store, sell, or transmit analytics, behavioral telemetry, or personal data without your explicit action.
- **Local Windows SMTC Media Sync**: Track titles, artist names, album titles, and thumbnails read from Windows Global System Media Transport Controls (SMTC) are processed strictly in memory on your local device.
- **Spotify OAuth Credentials**: When you voluntarily connect your Spotify account via OAuth 2.0 PKCE, your access/refresh tokens are stored locally in your Windows user AppData directory (`%APPDATA%/Spinora/spotify_cd_config.json`) and are only sent to official Spotify API endpoints.
- **Music Gift Box**: Network requests to `https://spinora.pages.dev/api/*` occur only when you explicitly open, react to, or submit a Music Gift Box entry. Optional email addresses provided for reply notifications are used solely for that purpose.
- **Public Metadata Lookups**: Song artwork and synced lyrics queries are sent to public music metadata endpoints (e.g., iTunes Search API / LRCLIB / Spotify API) using only the track title and artist name.

## Contact

For privacy or DMCA inquiries, please open an issue on GitHub or contact `dmca@spinora.org`.
