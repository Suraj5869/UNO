export type GameVariant = 0 | 1 | 2;
export const classicVariant: GameVariant = 0;
export const variants: ReadonlyArray<{id: GameVariant; name: string; enabled: boolean}> = [
  {id: 0, name: 'Classic UNO', enabled: true},
  {id: 1, name: 'UNO Flip', enabled: false},
  {id: 2, name: 'No Mercy', enabled: false},
];
export const colorName = (c: number) => ['Wild', 'Red', 'Yellow', 'Green', 'Blue'][c] || 'Wild';
export const colorClass = (c: number) => c === 0 ? 'wild' : colorName(c).toLowerCase();
export const cardLabel = (c: {type: number; number: number | null}) => c.type === 4 ? 'WILD' : c.type === 5 ? '+4' : c.type === 1 ? 'SKIP' : c.type === 2 ? '↻' : c.type === 3 ? '+2' : String(c.number ?? '?');
