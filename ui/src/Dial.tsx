import { formatDate, formatTime, type Snapshot } from "./api";

const maximumNotches = 72;

function rosette(radius: number, amplitude: number, petals: number, phase: number): string {
  const steps = petals * 12;
  const points = Array.from({ length: steps }, (_, step) => {
    const angle = (step / steps) * Math.PI * 2;
    const distance = radius + amplitude * Math.cos(petals * angle + phase);
    return `${(distance * Math.cos(angle)).toFixed(1)} ${(distance * Math.sin(angle)).toFixed(1)}`;
  });
  return `M${points.join("L")}Z`;
}

const engravings = [0, 1, 2, 3].flatMap((turn) => [
  rosette(118, 9, 24, (turn * Math.PI) / 2),
  rosette(97, 7, 18, (turn * Math.PI) / 2),
]);

interface DialProps {
  snapshots: Snapshot[];
  selected: Snapshot;
  onSelect: (snapshot: Snapshot) => void;
}

export function Dial({ snapshots, selected, onSelect }: DialProps) {
  const notches = snapshots.slice(0, maximumNotches);
  const angle = 360 / notches.length;
  const position = Math.max(0, notches.indexOf(selected));
  return (
    <div className="relative mx-auto max-w-72" aria-hidden="true">
      <svg viewBox="-172 -178 344 350">
        <g fill="none" stroke="var(--color-brass)" strokeWidth="0.6" opacity="0.8">
          {engravings.map((path) => (
            <path key={path} d={path} />
          ))}
          {[84, 131, 134, 163, 167].map((radius) => (
            <circle key={radius} r={radius} />
          ))}
        </g>
        <g className="transition-transform duration-500" style={{ transform: `rotate(${-position * angle}deg)` }}>
          {notches.map((snapshot, index) => (
            <g key={snapshot.id} transform={`rotate(${index * angle})`} onClick={() => onSelect(snapshot)} className="cursor-pointer">
              <rect x="-6" y="-163" width="12" height="29" fill="transparent" />
              <rect x="-2" y="-158" width="4" height="20" className={snapshot === selected ? "fill-gilt" : "fill-brass"} />
            </g>
          ))}
        </g>
        <path d="M-8 -177h16l-8 12z" className="fill-gilt" />
      </svg>
      <div className="absolute inset-0 grid place-content-center text-center">
        <span className="font-plate text-3xl font-bold text-gilt uppercase">{formatDate(selected.created)}</span>
        <span>{formatTime(selected.created)}</span>
      </div>
    </div>
  );
}
