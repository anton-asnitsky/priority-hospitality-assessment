# Response headers for every location (nginx drops server-level add_header once a location adds its own).
add_header X-Content-Type-Options "nosniff" always;
add_header X-Frame-Options "DENY" always;
add_header Referrer-Policy "no-referrer" always;
add_header Permissions-Policy "camera=(), microphone=(), geolocation=()" always;
add_header Cross-Origin-Opener-Policy "same-origin" always;
# style-src: AntD still injects its theme variables as <style> elements, so index.html responses add a per-response
# nonce ($style_nonce, set in the `/` location; empty elsewhere). 'unsafe-inline' stays forbidden (ADR 0016, D-14).
# worker-src / manifest-src (F-67, T-29): only the same-origin /sw.js and /manifest.webmanifest.
add_header Content-Security-Policy "default-src 'self'; script-src 'self'; style-src 'self' $style_nonce; img-src 'self' data:; font-src 'self' data:; connect-src 'self'; worker-src 'self'; manifest-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'" always;
