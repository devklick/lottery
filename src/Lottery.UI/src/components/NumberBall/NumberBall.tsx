import { Badge, MantineColorsTuple, useMantineTheme } from "@mantine/core";
import { CSSProperties, ReactNode } from "react";

interface NumberBallProps {
  selected: boolean;
  disabled?: boolean;
  value: number;
  onClick?(value: number): void;
  cursor?: CSSProperties["cursor"];
  colorRange?: MantineColorsTuple;
  /** Shown instead of the value, e.g. a placeholder for a number that hasn't been drawn yet. */
  label?: ReactNode;
}

export default function NumberBall({
  selected,
  disabled,
  value,
  cursor: _cursor,
  colorRange: _colorRange,
  label,
  onClick,
}: NumberBallProps) {
  const theme = useMantineTheme();
  const cursor = _cursor ?? (!disabled || selected ? "pointer" : "not-allowed");
  const colorRange =
    _colorRange ?? (selected ? theme.colors.blue : theme.colors.gray);

  function handleClick(value: number) {
    if (!disabled) {
      onClick?.(value);
    }
  }

  return (
    <Badge
      circle
      size="xl"
      component="button"
      variant="gradient"
      styles={() => {
        return {
          label: {
            textShadow: `1px 1px 3px ${theme.black}`,
          },
          root: {
            cursor,
            boxShadow: `3px 3px 3px ${theme.black}`,
            background: `radial-gradient(circle at 30% 30%, 
                          ${colorRange[3]} 0%, 
                          ${colorRange[5]} 40%, 
                          ${colorRange[8]} 75%)`,
          },
        };
      }}
      key={value}
      onClick={() => handleClick(value)}
      className="number-ball"
    >
      {label ?? value}
    </Badge>
  );
}
