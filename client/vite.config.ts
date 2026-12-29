import { defineConfig, loadEnv } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

export default defineConfig(({ command, mode }) => {
  // A production build without VITE_API_URL used to bake in the localhost
  // fallback silently and ship a site that could not reach the API for
  // anyone. Fail the build instead: the host must provide the real URL.
  if (command === 'build') {
    const env = loadEnv(mode, process.cwd(), '')
    const apiUrl = env.VITE_API_URL?.trim()
    if (!apiUrl || /localhost|127\.0\.0\.1/.test(apiUrl)) {
      throw new Error(
        'VITE_API_URL must be set to the production API URL before building ' +
          `(got ${apiUrl ? `"${apiUrl}"` : 'nothing'}). ` +
          'Set it in the host environment; see client/.env.example.',
      )
    }
  }

  return {
    plugins: [react(), tailwindcss()],
    server: {
      port: 5173,
      strictPort: true,
    },
  }
})
