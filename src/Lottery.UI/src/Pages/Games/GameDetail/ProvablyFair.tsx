import {
  ActionIcon,
  Button,
  CopyButton,
  Group,
  Text,
  Tooltip,
} from "@mantine/core";
import {
  IconCheck,
  IconCopy,
  IconInfoCircle,
  IconShieldCheck,
} from "@tabler/icons-react";
import { Link } from "react-router-dom";

import { GetGameResponse } from "./game.schema";
import { getDrawKind } from "./gameDraw";

interface ProvablyFairProps {
  game: GetGameResponse;
}

const explanation =
  "The result comes from a secret seed, sealed by this commitment before anyone could enter, and a public random value published at the draw time. Nobody, including us, can know or change it in advance.";

const notVerifiableReasons = {
  manual: "This game was resulted manually, so its seed isn't revealed.",
  legacy: "This game was created before provably fair draws were introduced.",
} as const;

/** The start and end of a hash, e.g. ee5864f2…52ae. */
function shorten(hash: string) {
  return hash.length > 16 ? `${hash.slice(0, 8)}…${hash.slice(-4)}` : hash;
}

/** A one-line summary of the game's provably fair draw, linking to its verification page. */
export default function ProvablyFair({ game }: ProvablyFairProps) {
  const drawKind = getDrawKind(game);
  const draw = game.provablyFair;

  if (drawKind !== "provablyFair" || !draw) {
    return (
      <Group gap="xs" justify="center">
        <Text c="dimmed">Not verifiable</Text>
        <Tooltip
          label={
            notVerifiableReasons[drawKind === "manual" ? "manual" : "legacy"]
          }
          multiline
          maw={300}
        >
          <IconInfoCircle size={18} aria-label="Why it can't be verified" />
        </Tooltip>
      </Group>
    );
  }

  const revealed = !!draw.revealedSeed;

  return (
    <Group justify="space-between" gap="sm">
      <Group gap="xs" wrap="nowrap">
        <IconShieldCheck size={20} />
        <Text>Provably fair</Text>
        <Tooltip label={explanation} multiline maw={320}>
          <IconInfoCircle size={18} aria-label="What this means" />
        </Tooltip>
      </Group>

      <Group gap={4} wrap="nowrap">
        <Text c="dimmed">Commitment:</Text>
        <Tooltip
          label={draw.commitment}
          multiline
          maw={320}
          style={{ wordBreak: "break-all" }}
        >
          <Text ff="monospace">{shorten(draw.commitment)}</Text>
        </Tooltip>
        <CopyButton value={draw.commitment}>
          {({ copied, copy }) => (
            <Tooltip label={copied ? "Copied" : "Copy commitment"}>
              <ActionIcon
                variant="subtle"
                color={copied ? "green" : "gray"}
                onClick={copy}
                aria-label="Copy commitment"
              >
                {copied ? <IconCheck size={16} /> : <IconCopy size={16} />}
              </ActionIcon>
            </Tooltip>
          )}
        </CopyButton>
      </Group>

      <Button
        component={Link}
        to={`/games/${game.id}/verify`}
        variant={revealed ? "filled" : "light"}
        size="xs"
      >
        {revealed ? "Verify this draw" : "How it's verified"}
      </Button>
    </Group>
  );
}
