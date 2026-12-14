import { useEffect, useMemo, useRef, useState } from "react";
import { CalendarDays, ChevronDown, ChevronLeft, ChevronRight, X } from "lucide-react";
import type { DateRange } from "react-day-picker";
import { Calendar } from "@/components/ui/calendar";
import { Popover, PopoverContent, PopoverTrigger } from "@/components/ui/popover";
import { FORM_CONTROL_CLS } from "@/components/form-row";
import { cn } from "@/lib/utils";

export interface JoiningDateRangeValue {
  /** Normalized YYYY-MM-DD start date (used internally for matching). */
  from?: string;
  /** Normalized YYYY-MM-DD end date (used internally for matching). */
  to?: string;
}

const MONTH_LABEL_FMT = new Intl.DateTimeFormat("en-US", { month: "long", year: "numeric" });

function startOfMonth(d: Date): Date {
  return new Date(d.getFullYear(), d.getMonth(), 1);
}

function shiftMonth(d: Date, delta: number): Date {
  return new Date(d.getFullYear(), d.getMonth() + delta, 1);
}

function toIsoDate(d: Date): string {
  const yyyy = d.getFullYear();
  const mm = String(d.getMonth() + 1).padStart(2, "0");
  const dd = String(d.getDate()).padStart(2, "0");
  return `${yyyy}-${mm}-${dd}`;
}

function parseIsoDate(iso?: string): Date | undefined {
  if (!iso) return undefined;
  const match = iso.match(/^(\d{4})-(\d{2})-(\d{2})$/);
  if (!match) return undefined;
  const year = Number(match[1]);
  const month = Number(match[2]);
  const day = Number(match[3]);
  const d = new Date(year, month - 1, day);
  if (
    Number.isNaN(d.getTime()) ||
    d.getFullYear() !== year ||
    d.getMonth() !== month - 1 ||
    d.getDate() !== day
  ) {
    return undefined;
  }
  return d;
}

/** Formats a Date strictly as DD-MM-YYYY. */
function formatDmyDate(d: Date): string {
  const dd = String(d.getDate()).padStart(2, "0");
  const mm = String(d.getMonth() + 1).padStart(2, "0");
  const yyyy = d.getFullYear();
  return `${dd}-${mm}-${yyyy}`;
}

/** Formats an internal YYYY-MM-DD value strictly as DD-MM-YYYY. */
function formatIsoAsDmy(iso?: string): string {
  const d = parseIsoDate(iso);
  return d ? formatDmyDate(d) : "";
}

/** Parses strict DD-MM-YYYY text into a local Date, rejecting calendar rollovers. */
function parseDmyDate(raw: string): Date | undefined {
  const trimmed = raw.trim();
  const match = trimmed.match(/^(\d{2})-(\d{2})-(\d{4})$/);
  if (!match) return undefined;
  const day = Number(match[1]);
  const month = Number(match[2]);
  const year = Number(match[3]);
  if (year < 1900 || year > 2100) return undefined;
  const d = new Date(year, month - 1, day);
  if (
    Number.isNaN(d.getTime()) ||
    d.getFullYear() !== year ||
    d.getMonth() !== month - 1 ||
    d.getDate() !== day
  ) {
    return undefined;
  }
  return d;
}

/** Auto-formats typed/pasted digits into DD-MM-YYYY while keeping deletions smooth. */
function formatDmyInput(raw: string, prev: string): string {
  const cleaned = raw.replace(/\//g, "-");
  if (cleaned.length < prev.length) {
    return cleaned.replace(/[^0-9-]/g, "").slice(0, 10);
  }
  const digits = cleaned.replace(/\D/g, "").slice(0, 8);
  if (digits.length <= 2) return digits;
  if (digits.length <= 4) return `${digits.slice(0, 2)}-${digits.slice(2)}`;
  return `${digits.slice(0, 2)}-${digits.slice(2, 4)}-${digits.slice(4)}`;
}

type PresetKey = "today" | "this-month" | "last-month" | "last-30-days";

function computePresetRange(preset: PresetKey, now = new Date()): JoiningDateRangeValue {
  const today = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  switch (preset) {
    case "today": {
      const iso = toIsoDate(today);
      return { from: iso, to: iso };
    }
    case "this-month": {
      const start = new Date(today.getFullYear(), today.getMonth(), 1);
      const end = new Date(today.getFullYear(), today.getMonth() + 1, 0);
      return { from: toIsoDate(start), to: toIsoDate(end) };
    }
    case "last-month": {
      const start = new Date(today.getFullYear(), today.getMonth() - 1, 1);
      const end = new Date(today.getFullYear(), today.getMonth(), 0);
      return { from: toIsoDate(start), to: toIsoDate(end) };
    }
    case "last-30-days": {
      const start = new Date(today.getFullYear(), today.getMonth(), today.getDate() - 29);
      return { from: toIsoDate(start), to: toIsoDate(today) };
    }
  }
}

const PRESETS: { key: PresetKey; label: string }[] = [
  { key: "today", label: "Today" },
  { key: "this-month", label: "This Month" },
  { key: "last-month", label: "Last Month" },
  { key: "last-30-days", label: "Last 30 Days" },
];

export function matchesJoiningDateRange(
  joiningDate: string | null | undefined,
  range: JoiningDateRangeValue,
): boolean {
  if (!range.from && !range.to) return true;
  if (!joiningDate || joiningDate === "—") return false;
  const normalized = joiningDate.slice(0, 10);
  if (!/^\d{4}-\d{2}-\d{2}$/.test(normalized)) return false;

  if (range.from && !range.to) {
    return normalized === range.from;
  }
  if (!range.from && range.to) {
    return normalized === range.to;
  }
  if (range.from && range.to) {
    const start = range.from <= range.to ? range.from : range.to;
    const end = range.from <= range.to ? range.to : range.from;
    return normalized >= start && normalized <= end;
  }
  return true;
}

export function JoiningDateFilter({
  value,
  onChange,
  className,
}: {
  value: JoiningDateRangeValue;
  onChange: (next: JoiningDateRangeValue) => void;
  className?: string;
}) {
  const [open, setOpen] = useState(false);

  const fromDate = useMemo(() => parseIsoDate(value.from), [value.from]);
  const toDate = useMemo(() => parseIsoDate(value.to), [value.to]);

  const [fromInput, setFromInput] = useState(() => formatIsoAsDmy(value.from));
  const [toInput, setToInput] = useState(() => formatIsoAsDmy(value.to));
  const [inputError, setInputError] = useState<string | null>(null);
  const [displayMonth, setDisplayMonth] = useState<Date>(() => startOfMonth(fromDate ?? new Date()));
  const wasOpenRef = useRef(false);

  useEffect(() => {
    setFromInput(formatIsoAsDmy(value.from));
    setToInput(formatIsoAsDmy(value.to));
    setInputError(null);
  }, [value.from, value.to]);

  useEffect(() => {
    if (open && !wasOpenRef.current) {
      setDisplayMonth(startOfMonth(fromDate ?? new Date()));
    }
    wasOpenRef.current = open;
  }, [open, fromDate]);

  const hasValue = Boolean(value.from || value.to);

  const activePreset = useMemo<PresetKey | null>(() => {
    if (!value.from || !value.to) return null;
    for (const preset of PRESETS) {
      const r = computePresetRange(preset.key);
      if (r.from === value.from && r.to === value.to) return preset.key;
    }
    return null;
  }, [value.from, value.to]);

  const triggerLabel = useMemo(() => {
    if (!value.from && !value.to) return "Joining Date";
    const fromStr = formatIsoAsDmy(value.from);
    const toStr = formatIsoAsDmy(value.to);
    if (fromStr && (!toStr || fromStr === toStr)) return fromStr;
    if (!fromStr && toStr) return toStr;
    return `${fromStr} → ${toStr}`;
  }, [value.from, value.to]);

  const calendarSelected: DateRange | undefined = useMemo(() => {
    if (!fromDate && !toDate) return undefined;
    return {
      from: fromDate ?? toDate,
      to: toDate,
    };
  }, [fromDate, toDate]);

  const handleDayClick = (day: Date) => {
    const clickedIso = toIsoDate(day);
    setInputError(null);

    if (!value.from || value.to) {
      onChange({ from: clickedIso, to: undefined });
      return;
    }

    if (clickedIso === value.from) {
      onChange({ from: clickedIso, to: clickedIso });
      return;
    }

    if (clickedIso < value.from) {
      onChange({ from: clickedIso, to: value.from });
    } else {
      onChange({ from: value.from, to: clickedIso });
    }
  };

  const commitManualInputs = (nextFromRaw: string, nextToRaw: string) => {
    const fromTrimmed = nextFromRaw.trim();
    const toTrimmed = nextToRaw.trim();

    if (!fromTrimmed && !toTrimmed) {
      setInputError(null);
      onChange({});
      return;
    }

    const parsedFrom = fromTrimmed ? parseDmyDate(fromTrimmed) : undefined;
    const parsedTo = toTrimmed ? parseDmyDate(toTrimmed) : undefined;

    if (fromTrimmed && !parsedFrom) {
      setInputError("Use DD-MM-YYYY format for From date");
      return;
    }
    if (toTrimmed && !parsedTo) {
      setInputError("Use DD-MM-YYYY format for To date");
      return;
    }

    if (parsedFrom && parsedTo && parsedFrom > parsedTo) {
      setInputError("From date cannot be after To date");
      return;
    }

    setInputError(null);
    if (parsedFrom && parsedTo) {
      setDisplayMonth(startOfMonth(parsedFrom));
      onChange({ from: toIsoDate(parsedFrom), to: toIsoDate(parsedTo) });
    } else if (parsedFrom) {
      setDisplayMonth(startOfMonth(parsedFrom));
      onChange({ from: toIsoDate(parsedFrom), to: undefined });
    } else if (parsedTo) {
      setDisplayMonth(startOfMonth(parsedTo));
      onChange({ from: toIsoDate(parsedTo), to: undefined });
    }
  };

  const handleFromChange = (raw: string) => {
    const formatted = formatDmyInput(raw, fromInput);
    setFromInput(formatted);
    setInputError(null);
    if (!formatted) {
      onChange(value.to ? { to: value.to } : {});
      return;
    }
    if (formatted.length === 10) {
      commitManualInputs(formatted, toInput);
    }
  };

  const handleToChange = (raw: string) => {
    const formatted = formatDmyInput(raw, toInput);
    setToInput(formatted);
    setInputError(null);
    if (!formatted) {
      onChange(value.from ? { from: value.from } : {});
      return;
    }
    if (formatted.length === 10) {
      commitManualInputs(fromInput, formatted);
    }
  };

  const handleClear = () => {
    setFromInput("");
    setToInput("");
    setInputError(null);
    onChange({});
  };

  return (
    <Popover open={open} onOpenChange={setOpen}>
      <PopoverTrigger asChild>
        <button
          type="button"
          className={cn(
            FORM_CONTROL_CLS,
            "flex h-9 w-full items-center justify-between gap-2 text-left text-xs font-normal transition-all select-none",
            hasValue
              ? "border-blue-500/50 bg-blue-500/5 font-medium text-foreground"
              : "border-input text-muted-foreground",
            open && "border-primary ring-2 ring-primary/20",
            className,
          )}
          aria-label="Filter by joining date"
        >
          <span className="flex min-w-0 items-center gap-1.5">
            <CalendarDays
              className={cn(
                "h-3.5 w-3.5 shrink-0",
                hasValue ? "text-primary" : "text-muted-foreground",
              )}
            />
            <span className="truncate tabular-nums">{triggerLabel}</span>
          </span>
          <span className="flex shrink-0 items-center gap-1">
            {hasValue && (
              <span
                role="button"
                tabIndex={0}
                onClick={(e) => {
                  e.stopPropagation();
                  handleClear();
                }}
                onKeyDown={(e) => {
                  if (e.key === "Enter" || e.key === " ") {
                    e.preventDefault();
                    e.stopPropagation();
                    handleClear();
                  }
                }}
                className="rounded p-0.5 text-muted-foreground hover:bg-muted hover:text-foreground"
                title="Clear joining date filter"
              >
                <X className="h-3 w-3" />
              </span>
            )}
            <ChevronDown
              className={cn(
                "h-3.5 w-3.5 text-muted-foreground transition-transform duration-200",
                open && "rotate-180",
              )}
            />
          </span>
        </button>
      </PopoverTrigger>

      <PopoverContent align="start" collisionPadding={12} className="w-[276px] max-w-[95vw] p-0 overflow-hidden">
        {/* Top Quick Filter Bar */}
        <div className="flex flex-wrap items-center justify-between gap-1 border-b border-border bg-muted/30 px-2.5 py-2">
          <div className="flex flex-wrap items-center gap-1">
            {PRESETS.map((preset) => {
              const isActive = activePreset === preset.key;
              return (
                <button
                  key={preset.key}
                  type="button"
                  onClick={() => {
                    const next = computePresetRange(preset.key);
                    const start = parseIsoDate(next.from);
                    if (start) setDisplayMonth(startOfMonth(start));
                    setInputError(null);
                    onChange(next);
                  }}
                  className={cn(
                    "rounded border px-1.5 py-0.5 text-[10px] font-medium transition-colors",
                    isActive
                      ? "border-primary bg-primary text-primary-foreground"
                      : "border-border/70 bg-card text-foreground hover:bg-accent",
                  )}
                >
                  {preset.label}
                </button>
              );
            })}
          </div>
          {hasValue && (
            <button
              type="button"
              onClick={handleClear}
              className="text-[11px] font-medium text-primary hover:underline"
            >
              Clear
            </button>
          )}
        </div>

        {/* Single Compact Range Calendar */}
        <div className="p-2.5">
          <div className="mb-1 flex items-center justify-between px-0.5">
            <button
              type="button"
              aria-label="Previous month"
              onClick={() => setDisplayMonth((m) => shiftMonth(m, -1))}
              className="inline-flex h-6 w-6 items-center justify-center rounded-md text-foreground hover:bg-accent"
            >
              <ChevronLeft className="h-3.5 w-3.5" />
            </button>
            <span className="text-[11px] font-semibold text-foreground">
              {MONTH_LABEL_FMT.format(displayMonth)}
            </span>
            <button
              type="button"
              aria-label="Next month"
              onClick={() => setDisplayMonth((m) => shiftMonth(m, 1))}
              className="inline-flex h-6 w-6 items-center justify-center rounded-md text-foreground hover:bg-accent"
            >
              <ChevronRight className="h-3.5 w-3.5" />
            </button>
          </div>

          <Calendar
            mode="range"
            selected={calendarSelected}
            onDayClick={handleDayClick}
            month={displayMonth}
            hideNavigation
            disableNavigation
            showOutsideDays
            captionLayout="label"
            classNames={{
              month_caption: "hidden",
              nav: "hidden",
              weekdays: "flex gap-0.5",
              weekday: "text-muted-foreground flex-1 select-none text-[10px] font-medium text-center",
              week: "mt-1 flex w-full gap-0.5",
              day: "group/day relative aspect-square h-full w-full select-none p-0 text-center [&_button]:rounded-md [&_button]:text-[11px]",
            }}
            className="w-full p-0 [--cell-size:1.85rem] text-[11px]"
          />
        </div>

        {/* Bottom DD-MM-YYYY Inputs + Done */}
        <div className="border-t border-border bg-muted/20 px-2.5 py-2 space-y-1.5">
          {inputError && (
            <p className="text-[10px] font-medium text-destructive">{inputError}</p>
          )}
          <div className="flex items-center gap-1.5">
            <div className="relative flex-1">
              <input
                type="text"
                inputMode="numeric"
                placeholder="DD-MM-YYYY"
                value={fromInput}
                maxLength={10}
                onChange={(e) => handleFromChange(e.target.value)}
                onBlur={() => {
                  if (fromInput.trim() && !parseDmyDate(fromInput)) {
                    setInputError("Use DD-MM-YYYY format for From date");
                  }
                }}
                className="h-7 w-full rounded-md border border-input bg-card px-2 pr-6 text-[11px] tabular-nums outline-none focus-visible:ring-2 focus-visible:ring-ring"
              />
              <CalendarDays className="pointer-events-none absolute right-1.5 top-1/2 h-3 w-3 -translate-y-1/2 text-muted-foreground" />
            </div>
            <span className="shrink-0 text-[11px] font-medium text-muted-foreground">—</span>
            <div className="relative flex-1">
              <input
                type="text"
                inputMode="numeric"
                placeholder="DD-MM-YYYY"
                value={toInput}
                maxLength={10}
                onChange={(e) => handleToChange(e.target.value)}
                onBlur={() => {
                  if (toInput.trim() && !parseDmyDate(toInput)) {
                    setInputError("Use DD-MM-YYYY format for To date");
                  }
                }}
                className="h-7 w-full rounded-md border border-input bg-card px-2 pr-6 text-[11px] tabular-nums outline-none focus-visible:ring-2 focus-visible:ring-ring"
              />
              <CalendarDays className="pointer-events-none absolute right-1.5 top-1/2 h-3 w-3 -translate-y-1/2 text-muted-foreground" />
            </div>
            <button
              type="button"
              onClick={() => setOpen(false)}
              className="shrink-0 rounded-md bg-primary px-2.5 py-1 text-[11px] font-medium text-primary-foreground hover:bg-primary/90"
            >
              Done
            </button>
          </div>
        </div>
      </PopoverContent>
    </Popover>
  );
}
