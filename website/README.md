# Nek Notch website

A static site (no build step) for downloading Nek Notch.

## Before you deploy
Open `index.html`, find the two lines near the bottom:

    const GITHUB    = "d17100705-ai/NekNotch";
    const INSTALLER = "NekNotch-Setup-1.0.0.exe";

Set GITHUB to your repo (username/repo) and INSTALLER to the exact file name you attached to the GitHub release.
Every Download button and GitHub link on the page updates from those two values.

## Deploy on Vercel
1. Put this folder in a GitHub repo (or use the Vercel CLI: `npx vercel`).
2. On vercel.com choose Add New, then Project, and import the repo.
3. Framework Preset: Other. Leave the build command and output directory empty.
4. Click Deploy.

When you ship a new version, upload the new installer to a GitHub release and update INSTALLER if the file name changed.
