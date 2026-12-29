/** @type {import('tailwindcss').Config} */
// The colours live in src/palette.css, where light and dark each fill them in.
// Tailwind's own names keep working: "blue" is the studio's green, "orange" its lime.
const shades = [50, 100, 200, 300, 400, 500, 600, 700, 800, 900, 950]
const families = {slate: 'n', gray: 'n', zinc: 'n', blue: 'g', sky: 'g', primary: 'g', indigo: 'g', cyan: 'g', teal: 'e', orange: 'o', yellow: 'a', amber: 'a', emerald: 'e', green: 'e', red: 'r', rose: 'r', violet: 'v', purple: 'v', fuchsia: 'v', info: 'i'}
const token = name => `rgb(var(--${name}) / <alpha-value>)`
const colors = Object.fromEntries(Object.entries(families).map(([family, key]) => [
  family, Object.fromEntries(shades.map(s => [s, token(`${key}-${s}`)]))
]))

// A fill that carries white text, and the pale text that sits on a dark panel, stay as they are in both themes.
const fixed = {'n':['245 248 242','236 241 232','223 231 220','195 207 194','94 109 100','86 101 92','66 84 74','47 66 56','28 48 38','12 31 22','7 21 15'],'g':['238 247 236','224 240 223','197 226 200','147 199 162','63 145 105','36 117 79','27 90 65','22 76 55','16 59 42','14 43 31','10 32 22'],'o':['247 255 223','238 255 189','221 245 138','210 255 79','210 255 79','210 255 79','86 112 10','71 93 8','56 74 6','42 56 5','28 37 3'],'r':['255 240 235','255 228 220','255 203 189','255 164 141','243 122 94','198 54 24','192 55 26','168 44 20','134 35 16','100 26 12','66 15 6'],'a':['255 248 227','255 239 194','251 223 149','243 199 91','255 198 74','185 127 5','143 94 0','120 80 0','95 63 0','74 48 0','47 30 0'],'e':['233 248 234','216 241 220','181 227 191','127 203 149','63 174 114','31 138 84','22 115 69','18 95 57','15 77 47','11 58 35','7 38 23'],'v':['243 241 255','231 227 255','211 204 251','179 168 243','141 128 224','111 98 201','91 79 181','75 65 153','60 52 122','44 38 92','28 24 61'],'i':['234 244 253','215 234 251','181 215 246','130 187 238','63 143 216','31 115 192','24 95 162','18 76 132','15 59 103','11 42 74','7 27 48']}
const hold = from => Object.fromEntries(Object.entries(families).map(([family, key]) => [
  family, Object.fromEntries(shades.map((s, i) => [s, from(s) ? `rgb(${fixed[key][i]} / <alpha-value>)` : token(`${key}-${s}`)]))
]))

export default {
  content: ['./index.html', './src/**/*.{vue,js,ts,jsx,tsx}'],
  darkMode: ['selector', '[data-theme="dark"]'],
  theme: {
    extend: {
      colors,
      backgroundColor: { ...hold(s => s >= 500), white: token('card') },
      textColor: hold(s => s <= 300),
      gradientColorStops: { white: token('card') },
      fontFamily: {
        sans: ['Figtree', '"Segoe UI Variable Text"', '"Segoe UI"', 'system-ui', 'sans-serif'],
        display: ['Bricolage', '"Segoe UI Variable Display"', '"Segoe UI"', 'system-ui', 'sans-serif']
      }
    }
  },
  plugins: []
}
