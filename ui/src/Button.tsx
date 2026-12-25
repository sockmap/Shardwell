import type { ComponentProps } from "react";

export function Button({ strong = false, type = "button", className = "", ...rest }: ComponentProps<"button"> & { strong?: boolean }) {
  const tone = strong ? "border-brass bg-brass text-vault hover:bg-gilt" : "border-line bg-recess text-gilt hover:border-brass";
  return (
    <button
      type={type}
      className={`min-h-10 border px-4 font-plate font-semibold tracking-wide uppercase transition-colors disabled:opacity-50 ${tone} ${className}`}
      {...rest}
    />
  );
}
