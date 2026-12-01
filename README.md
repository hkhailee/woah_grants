# woah_grants

A small web app for poking around US federal grant data. Pick a state to see the latest grants awarded there, or check out the "big fish": the 10 largest new grants nationwide from the last 9 months. Click a grant and it gives you a short plain-English summary of what the money is for.

Grant data comes from the [USAspending API](https://api.usaspending.gov). Summaries are written by Google's Gemini, and the yearly funding math is done in code, not by the model.

<img width="680" height="612" alt="woah_grants-demo" src="https://github.com/user-attachments/assets/51f6d51c-4e94-470a-b96d-f9e73a4ab4d4" />

## How it works

- **Server** (ASP.NET Core, .NET 10): calls USAspending for grant data and Gemini for summaries. It also serves the frontend.
- **Client** (React + TypeScript + Vite): the page itself.

There's no database. Results for the big fish list are cached for an hour, and summaries are cached for a day so the same grant doesn't get summarized twice.

## Running it locally

You'll need the .NET 10 SDK and Node.

### 1. Add a Gemini API key

You can get a free key from [Google AI Studio](https://aistudio.google.com/apikey). The key is stored with .NET user secrets, which live outside the project folder, so it never ends up in git:

```bash
cd woah_grants.Server
dotnet user-secrets set "Gemini:ApiKey" "<your key>"
```

Everything except the summaries works without a key.

### 2. Start it

Pick one:

- **Visual Studio:** open `woah_grants.slnx` and hit F5. It starts the server and the frontend together.
- **PowerShell:** run `.\init.ps1` from the project folder. It opens the server and the frontend in two windows.

Then go to https://localhost:57337. The first time, it will ask to trust a local development certificate.

## Rate limits

The summarize endpoint spends quota on your Gemini key, so it's limited to 5 requests a minute per visitor and 200 a day total. The grant endpoints are limited to 60 a minute per visitor. You can change these in `woah_grants.Server/appsettings.json` under `RateLimits`.

## Credits

Grant data is public data from [USAspending.gov](https://www.usaspending.gov). This project isn't affiliated with the US government.
