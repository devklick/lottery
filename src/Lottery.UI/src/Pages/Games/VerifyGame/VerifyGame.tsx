import {
  Alert,
  Anchor,
  Button,
  Group,
  Skeleton,
  Stack,
  Text,
  ThemeIcon,
  Title,
  useMantineTheme,
} from "@mantine/core";
import {
  IconAlertTriangle,
  IconCheck,
  IconClock,
  IconInfoCircle,
  IconRefresh,
  IconX,
} from "@tabler/icons-react";
import { useQuery } from "@tanstack/react-query";
import dateFormat from "dateformat";
import { useParams } from "react-router-dom";

import { fetchDrandRound } from "../../../common/provablyFair/drand";
import {
  CheckStatus,
  VerificationReport,
  verifyGame,
} from "../../../common/provablyFair/verify";
import AnchorLink from "../../../components/AnchorLink/AnchorLink";
import CopyableValue from "../../../components/CopyableValue";
import NumberBall from "../../../components/NumberBall/NumberBall";
import Page from "../../../components/Page/Page";
import PageSection from "../../../components/PageSection/PageSection";
import { GetGameResponse, ProvablyFairDraw } from "../GameDetail/game.schema";
import {
  getDrawCount,
  getDrawKind,
  getWinningNumbers,
} from "../GameDetail/gameDraw";
import gameService from "../gameService";

interface Params extends Record<string, string | undefined> {
  id: string;
}

type ProvablyFairGame = GetGameResponse & { provablyFair: ProvablyFairDraw };

const utcFormat = "UTC:dd/mm/yyyy HH:MM:ss 'UTC'";

const statusIcons: Record<
  CheckStatus,
  { color: string; icon: React.ReactNode }
> = {
  passed: { color: "green", icon: <IconCheck size={18} /> },
  failed: { color: "red", icon: <IconX size={18} /> },
  unavailable: { color: "gray", icon: <IconClock size={18} /> },
};

function Summary({ report }: { report: VerificationReport }) {
  const failed = report.checks.filter((c) => c.status === "failed").length;
  if (failed > 0) {
    return (
      <Alert
        color="red"
        icon={<IconAlertTriangle />}
        title="Verification failed"
        w="100%"
      >
        {failed === 1 ? "A check failed" : `${failed} checks failed`}: see
        below.
      </Alert>
    );
  }
  if (report.checks.every((c) => c.status === "passed")) {
    return (
      <Alert
        color="green"
        icon={<IconCheck />}
        title="Every check passed"
        w="100%"
      >
        The winning numbers were drawn fairly, from inputs fixed before anyone
        could know the result.
      </Alert>
    );
  }
  return (
    <Alert
      color="blue"
      icon={<IconInfoCircle />}
      title="Nothing has failed"
      w="100%"
    >
      Some checks can't be made yet: see below.
    </Alert>
  );
}

function Checks({ game }: { game: ProvablyFairGame }) {
  const { colors } = useMantineTheme();
  const draw = game.provablyFair;

  const report = useQuery({
    queryKey: [
      "game-verification",
      game.id,
      draw.revealedSeed,
      draw.beaconRandomness,
      draw.beaconSignature,
    ],
    queryFn: () =>
      verifyGame(
        {
          gameId: game.id,
          drawTime: game.drawTime,
          selectionNumbers: game.selections.map((s) => s.selectionNumber),
          prizes: game.prizes,
          algorithmVersion: draw.algorithmVersion,
          commitment: draw.commitment,
          beaconRound: draw.beaconRound,
          revealedSeed: draw.revealedSeed,
          beaconRandomness: draw.beaconRandomness,
          beaconSignature: draw.beaconSignature,
          winningNumbers:
            game.gameStatus === "resulted" ? getWinningNumbers(game) : [],
        },
        { fetchRound: fetchDrandRound },
      ),
    retry: false,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
  });

  return (
    <PageSection
      title="Checks"
      alignChildren="start"
      subheader="These checks run in your browser, using only the published values and the round fetched directly from drand."
      footer={
        <Group>
          <Button
            variant="light"
            leftSection={<IconRefresh size={18} />}
            loading={report.isFetching}
            onClick={() => report.refetch()}
          >
            Run again
          </Button>
        </Group>
      }
    >
      {report.isPending && <Skeleton height={240} />}
      {report.isError && (
        <Alert color="red" icon={<IconAlertTriangle />} w="100%">
          The checks couldn't be run: {report.error.message}
        </Alert>
      )}
      {report.data && (
        <Stack w="100%" gap="md" ta="left">
          <Summary report={report.data} />
          {report.data.checks.map((check, i) => (
            <Group key={check.id} wrap="nowrap" align="start">
              <ThemeIcon
                color={statusIcons[check.status].color}
                radius="xl"
                variant="light"
              >
                {statusIcons[check.status].icon}
              </ThemeIcon>
              <Stack gap={0}>
                <Text fw={500}>
                  {i + 1}. {check.title}
                </Text>
                <Text size="sm" c="dimmed" style={{ wordBreak: "break-word" }}>
                  {check.detail}
                </Text>
              </Stack>
            </Group>
          ))}

          {game.gameStatus === "voided" && report.data.recalculatedNumbers && (
            <Stack gap="xs" align="center">
              <Text>The result the game would have had:</Text>
              <Group justify="center">
                {report.data.recalculatedNumbers.map((n) => (
                  <NumberBall
                    key={n}
                    value={n}
                    selected
                    colorRange={colors.gray}
                    cursor="default"
                  />
                ))}
              </Group>
            </Stack>
          )}

          <Text size="sm" c="dimmed">
            This page doesn't check the round's BLS signature against drand's
            public key. To check it, use one of{" "}
            <Anchor
              href="https://docs.drand.love"
              target="_blank"
              rel="noreferrer"
            >
              drand's client libraries
            </Anchor>
            .
          </Text>
        </Stack>
      )}
    </PageSection>
  );
}

function Inputs({ game }: { game: ProvablyFairGame }) {
  const draw = game.provablyFair;
  const notYet = "Published after the draw";
  const winningNumbers = getWinningNumbers(game);

  return (
    <PageSection
      title="Inputs"
      alignChildren="start"
      collapsable
      initialCollapsed={false}
    >
      {/* Left-aligned: the app's root centres text by default. */}
      <Stack w="100%" gap="md" ta="left">
        <CopyableValue label="Game id" value={game.id} />
        <CopyableValue
          label="Draw time"
          value={dateFormat(game.drawTime, utcFormat)}
        />
        <CopyableValue
          label="Algorithm version"
          value={String(draw.algorithmVersion)}
        />
        <CopyableValue
          label="Commitment"
          value={draw.commitment}
          description="Published when the game was created, before any entries"
        />
        <CopyableValue
          label="drand round"
          value={draw.beaconRound}
          description={`drand quicknet, published at ${dateFormat(draw.beaconPublishTime, utcFormat)}`}
        />
        <CopyableValue
          label="Revealed seed"
          value={draw.revealedSeed ?? notYet}
        />
        <CopyableValue
          label="Round randomness"
          value={draw.beaconRandomness ?? notYet}
        />
        <CopyableValue
          label="Round signature"
          value={draw.beaconSignature ?? notYet}
        />
        <CopyableValue
          label="Selection numbers"
          value={game.selections
            .map((s) => s.selectionNumber)
            .sort((a, b) => a - b)
            .join(", ")}
        />
        <CopyableValue
          label="Numbers drawn"
          value={String(getDrawCount(game))}
          description="The top prize's match count"
        />
        {game.gameStatus === "resulted" && (
          <CopyableValue
            label="Winning numbers (in draw order)"
            value={winningNumbers.join(", ")}
          />
        )}
      </Stack>
    </PageSection>
  );
}

function HowItWorks() {
  const sections = [
    {
      title: "Secret seed",
      text: "Before anyone can enter a game, we generate a secret seed for it and publish its commitment: a fingerprint (SHA-256 hash) of the seed and the game's id. No other seed matches the commitment, so it proves the seed is never changed. The seed is revealed after the draw, so anyone can check it against the commitment.",
    },
    {
      title: "Public randomness",
      text: "The draw also uses a random value from drand, a public service run by independent organisations. drand publishes a new value (a round) every 3 seconds, and nobody can know a round's value before it's published. A game uses the first round published at or after its draw time, after entries have closed, so nobody can know the result while entries are open. The round can't change once the game opens.",
    },
    {
      title: "The draw",
      text: "At the draw time, the seed, the round's random value and the game's id are combined with HMAC-SHA256 into a stream of random numbers, which picks the winning numbers from the game's selection numbers without bias.",
    },
    {
      title: "Checking it",
      text: "Once the seed is revealed, anyone can repeat every step, as the checks on this page do.",
    },
  ];

  return (
    <PageSection
      title="How the draw works"
      alignChildren="start"
      collapsable
      initialCollapsed={false}
    >
      <Stack gap="md" ta="left">
        {sections.map((section) => (
          <Stack key={section.title} gap={4}>
            <Title order={4}>{section.title}</Title>
            <Text>{section.text}</Text>
          </Stack>
        ))}
      </Stack>
    </PageSection>
  );
}

export default function VerifyGame() {
  const { id } = useParams<Params>() as Params;

  const query = useQuery({
    queryKey: ["game", id],
    queryFn: async () => await gameService.getGame({ route: { id } }),
  });

  const game = query.data;
  const drawKind = game && getDrawKind(game);

  return (
    <Page title={{ value: "Verify the draw" }}>
      <Group justify="space-between">
        <Skeleton visible={query.isLoading} w="auto">
          <Text size="lg">{game?.name ?? "Game"}</Text>
        </Skeleton>
        <AnchorLink to={`/games/${id}`}>Back to the game</AnchorLink>
      </Group>

      {query.isLoading && <Skeleton height={300} />}
      {query.isError && (
        <Alert color="red" icon={<IconAlertTriangle />}>
          The game couldn't be loaded.
        </Alert>
      )}

      {drawKind === "legacy" && (
        <Alert color="gray" icon={<IconInfoCircle />} title="Can't be verified">
          This game was created before provably fair draws were introduced.
        </Alert>
      )}
      {drawKind === "manual" && (
        <Alert color="gray" icon={<IconInfoCircle />} title="Can't be verified">
          This game was resulted manually, so its seed isn't revealed.
        </Alert>
      )}

      {game?.provablyFair && drawKind === "provablyFair" && (
        <>
          <Checks game={{ ...game, provablyFair: game.provablyFair }} />
          <Inputs game={{ ...game, provablyFair: game.provablyFair }} />
        </>
      )}
      {game && <HowItWorks />}
    </Page>
  );
}
