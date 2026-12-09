// Placeholder content so the layout can be judged before the tournament API exists.
export type TournamentStatus = 'Draft' | 'Registration' | 'Running' | 'Finished'

export type TournamentCard = {
  id: number
  name: string
  slug: string
  status: TournamentStatus
  teams: number
  slots: number
  startsAt: string
  format: string
  hue: number
}

export const tournaments: TournamentCard[] = [
  {
    id: 1,
    name: 'Rift Open',
    slug: 'rift-open',
    status: 'Registration',
    teams: 11,
    slots: 16,
    startsAt: '2026-12-18',
    format: 'R16 BO1 / SF BO3 / Final BO5',
    hue: 352,
  },
  {
    id: 2,
    name: 'Ascent Clash',
    slug: 'ascent-clash',
    status: 'Running',
    teams: 8,
    slots: 8,
    startsAt: '2026-12-09',
    format: 'QF BO1 / SF BO3 / Final BO3',
    hue: 196,
  },
  {
    id: 3,
    name: 'Haven Cup',
    slug: 'haven-cup',
    status: 'Draft',
    teams: 0,
    slots: 16,
    startsAt: '2027-01-08',
    format: 'R16 BO1 / Final BO5',
    hue: 32,
  },
  {
    id: 4,
    name: 'Bind Invitational',
    slug: 'bind-invitational',
    status: 'Finished',
    teams: 8,
    slots: 8,
    startsAt: '2026-11-22',
    format: 'QF BO1 / Final BO3',
    hue: 268,
  },
]

export const standings = [
  { team: 'Nile Vipers', tag: 'NVL', w: 4, l: 1, mapDiff: '+6' },
  { team: 'Cairo Syndicate', tag: 'CSY', w: 3, l: 2, mapDiff: '+3' },
  { team: 'Delta Five', tag: 'DLT', w: 3, l: 2, mapDiff: '+1' },
  { team: 'Zagazig Wolves', tag: 'ZGW', w: 2, l: 3, mapDiff: '-2' },
  { team: 'Red Sea', tag: 'RDS', w: 2, l: 3, mapDiff: '-3' },
  { team: 'Pharaohs', tag: 'PHR', w: 1, l: 4, mapDiff: '-5' },
]

export const bracket = [
  {
    round: 'Quarterfinals',
    bestOf: 1,
    matches: [
      { a: 'Nile Vipers', b: 'Pharaohs', scoreA: 13, scoreB: 7, done: true },
      { a: 'Cairo Syndicate', b: 'Red Sea', scoreA: 13, scoreB: 10, done: true },
      { a: 'Delta Five', b: 'Zagazig Wolves', scoreA: 9, scoreB: 13, done: true },
      { a: 'TBD', b: 'TBD', scoreA: null, scoreB: null, done: false },
    ],
  },
  {
    round: 'Semifinals',
    bestOf: 3,
    matches: [
      { a: 'Nile Vipers', b: 'Cairo Syndicate', scoreA: null, scoreB: null, done: false },
      { a: 'Zagazig Wolves', b: 'TBD', scoreA: null, scoreB: null, done: false },
    ],
  },
  {
    round: 'Final',
    bestOf: 5,
    matches: [{ a: 'TBD', b: 'TBD', scoreA: null, scoreB: null, done: false }],
  },
]

export const mapPool = [
  { name: 'Ascent', picked: 6 },
  { name: 'Bind', picked: 4 },
  { name: 'Haven', picked: 5 },
  { name: 'Split', picked: 3 },
  { name: 'Lotus', picked: 2 },
  { name: 'Sunset', picked: 1 },
  { name: 'Icebox', picked: 0 },
]

export const rosters: Record<string, string[]> = {
  NVL: ['vipers#eg1', 'khaled#4040', 'zezo#ace', 'nour#fps', 'tarek#0001'],
  CSY: ['syn#cairo', 'omar#777', 'youssef#ok', 'hazem#x', 'mina#v'],
  DLT: ['delta#one', 'sherif#55', 'adel#gg', 'bassel#22', 'kareem#9'],
  ZGW: ['wolf#zg', 'amr#1313', 'hany#z', 'saeed#77', 'fady#q'],
  RDS: ['redsea#r', 'mostafa#1', 'ihab#2', 'gamal#3', 'ziad#4'],
  PHR: ['pharaoh#p', 'anas#5', 'tamer#6', 'wael#7', 'sherif#8'],
}
