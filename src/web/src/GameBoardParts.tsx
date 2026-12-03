import { cardLabel } from './gameVariants';

export function CardFace({card}: {card: {type: number; number: number | null}}) {
  return <><span className="card-corner">{cardLabel(card)}</span><b>{cardLabel(card)}</b><span className="card-logo">UNO</span></>;
}

export function TurnAvatar({ label, active, progress, urgent, className }: { label: string; active: boolean; progress: number; urgent: boolean; className: string }) {
  const circumference = 144.51;
  return <div className="turn-avatar-frame"><svg className="turn-avatar-ring" viewBox="0 0 54 54" aria-hidden="true"><circle className="turn-ring-track" cx="27" cy="27" r="23" /><circle className={'turn-ring-progress ' + (active ? 'active ' : '') + (urgent && active ? 'urgent' : '')} cx="27" cy="27" r="23" style={{ strokeDashoffset: active ? circumference * (1 - progress) : circumference }} /></svg><div className={className}>{label}</div></div>;
}

