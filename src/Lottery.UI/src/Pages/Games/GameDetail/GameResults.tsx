import { Alert, Group, Skeleton, Text, useMantineTheme } from "@mantine/core";
import { IconBan } from "@tabler/icons-react";
import dateFormat from "dateformat";

import { GetGameResponse, gameVoidReasonDescriptions } from "./game.schema";
import { getDrawCount, getDrawKind, getWinningNumbers } from "./gameDraw";
import AnchorLink from "../../../components/AnchorLink/AnchorLink";
import NumberBall from "../../../components/NumberBall/NumberBall";
import PageSection from "../../../components/PageSection/PageSection";

interface GameResultsProps {
  game: GetGameResponse | undefined;
  loading: boolean;
}

const dateTimeFormat = "dd/mm/yyyy HH:MM";

export default function GameResults({ game, loading }: GameResultsProps) {
  const { colors } = useMantineTheme();

  if (loading || !game) {
    return (
      <PageSection title="Results">
        <Skeleton height={44} />
      </PageSection>
    );
  }

  const drawKind = getDrawKind(game);
  const verifyLink = `/games/${game.id}/verify`;

  if (game.gameStatus === "voided") {
    return (
      <PageSection title="Results" collapsable initialCollapsed={false}>
        <Alert
          color="red"
          icon={<IconBan />}
          title={`Voided${game.voidedAt ? ` on ${dateFormat(game.voidedAt, dateTimeFormat)}` : ""}`}
          w={"100%"}
        >
          <Text size="sm">
            {game.voidReason
              ? gameVoidReasonDescriptions[game.voidReason]
              : "The game was voided."}{" "}
            It won't be drawn, and no prizes will be awarded.
          </Text>
          {game.provablyFair?.revealedSeed && (
            <Text size="sm" mt="xs">
              Its seed has been revealed, so you can{" "}
              <AnchorLink to={verifyLink}>
                check what the result would have been
              </AnchorLink>
              .
            </Text>
          )}
        </Alert>
      </PageSection>
    );
  }

  if (game.gameStatus === "resulted") {
    return (
      <PageSection
        title="Results"
        collapsable
        initialCollapsed={false}
        subheader={
          drawKind === "provablyFair"
            ? "The winning numbers, in the order they were drawn"
            : "The winning numbers"
        }
      >
        <Group justify="center">
          {getWinningNumbers(game).map((n) => (
            <NumberBall
              key={n}
              value={n}
              selected
              colorRange={colors.green}
              cursor="default"
            />
          ))}
        </Group>
        {drawKind === "provablyFair" && (
          <AnchorLink to={verifyLink}>Verify this draw</AnchorLink>
        )}
        {drawKind === "manual" && (
          <Text size="sm" c="dimmed">
            These numbers were entered manually, so they can't be verified.
          </Text>
        )}
        {drawKind === "legacy" && (
          <Text size="sm" c="dimmed">
            This game was drawn before provably fair draws were introduced, so
            it can't be verified.
          </Text>
        )}
      </PageSection>
    );
  }

  const waiting = game.drawTime <= new Date();
  return (
    <PageSection
      title="Results"
      collapsable
      subheader={
        waiting
          ? "The numbers will be drawn shortly"
          : `The numbers will be drawn at ${dateFormat(game.drawTime, dateTimeFormat)}`
      }
    >
      <Group justify="center">
        {Array.from({ length: getDrawCount(game) }, (_, i) => (
          <NumberBall
            key={i}
            value={0}
            label="?"
            selected={false}
            cursor="default"
          />
        ))}
      </Group>
    </PageSection>
  );
}
