# UNO Native Mobile — Batch 13.1

Android and iOS client using React Native, Expo and TypeScript. The existing .NET API remains authoritative. No direct Supabase access or duplicated game engine.

## Bootstrap

From repository root, initialize the existing placeholder directory using the official Expo blank TypeScript template (Node 22 or newer):

```powershell
npx create-expo-app@latest src/mobile --template blank-typescript
cd src/mobile
npx expo install expo-secure-store react-native-safe-area-context
npm install @microsoft/signalr
npx expo start
```

If the initializer refuses the nonempty directory, initialize in a temporary sibling directory and copy generated files into src/mobile, preserving this README and repository metadata. Commit the generated package lock. Use the SDK-compatible dependencies selected by Expo rather than guessing native package versions.

## Production endpoints

- API: https://uno-api-zxyg.onrender.com
- SignalR: https://uno-api-zxyg.onrender.com/hubs/uno-room

Set EXPO_PUBLIC_API_URL and EXPO_PUBLIC_SIGNALR_URL in local .env. These URLs are public configuration, not secrets. Never embed database credentials, JWT signing keys or email provider keys.

## Authentication boundary

Native session transport requires an explicit review of the existing browser-cookie refresh contract. Keep browser security intact. Use platform secure storage for native refresh credentials only after a dedicated server contract is implemented and tested. Keep access tokens in memory. Do not store credentials in AsyncStorage or logs.

## Acceptance

13.1 is complete only after generated Expo scaffold, lockfile, TypeScript check and Android launch are verified. This commit records bootstrap and architecture only; native dependencies and runtime are not yet installed or tested.
