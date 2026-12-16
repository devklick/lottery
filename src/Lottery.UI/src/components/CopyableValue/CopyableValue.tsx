import {
  ActionIcon,
  CopyButton,
  Group,
  Stack,
  Text,
  Tooltip,
} from "@mantine/core";
import { IconCheck, IconCopy } from "@tabler/icons-react";
import { ReactNode } from "react";

interface CopyableValueProps {
  /** Labels the value, and its copy button. */
  label: string;
  /** Hides the label, e.g. when a heading already names the value. It still labels the copy button. */
  hideLabel?: boolean;
  value: string;
  /** Shown under the value. */
  description?: ReactNode;
}

/** A labelled value, such as a hash, shown in full in a monospace font with a copy button. */
export default function CopyableValue({
  label,
  hideLabel,
  value,
  description,
}: CopyableValueProps) {
  return (
    // Left-aligned: the app's root centres text by default.
    <Stack gap={2} w={"100%"} ta="left" className="copyable-value">
      {!hideLabel && (
        <Text size="sm" c="dimmed">
          {label}
        </Text>
      )}
      <Group gap="xs" wrap="nowrap" align="start">
        <Text
          ff="monospace"
          size="sm"
          style={{ wordBreak: "break-all" }}
          flex={1}
        >
          {value}
        </Text>
        <CopyButton value={value}>
          {({ copied, copy }) => (
            <Tooltip label={copied ? "Copied" : `Copy ${label.toLowerCase()}`}>
              <ActionIcon
                variant="subtle"
                color={copied ? "green" : "gray"}
                onClick={copy}
                aria-label={`Copy ${label.toLowerCase()}`}
              >
                {copied ? <IconCheck size={16} /> : <IconCopy size={16} />}
              </ActionIcon>
            </Tooltip>
          )}
        </CopyButton>
      </Group>
      {description && (
        <Text size="xs" c="dimmed">
          {description}
        </Text>
      )}
    </Stack>
  );
}
