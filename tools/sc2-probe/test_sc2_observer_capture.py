"""Fake-transport tests for the observer terminal/replay capture lifecycle."""
from __future__ import annotations

import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace

from sc2_evidence_capture import EvidenceError
from sc2_observer_capture import (
    ObserverCaptureError,
    capture_observer_terminal_replay,
)


class Payload(SimpleNamespace):
    def SetInParent(self):
        self.present = True


class Request:
    def __init__(self):
        self.id = None
        self.observation = Payload(disable_fog=False)
        self.save_replay = Payload()
        self.replay_info = Payload(replay_data=b"")
    def HasField(self, name):
        return name == "id" and self.id is not None

    def WhichOneof(self, _name):
        if self.save_replay.present if hasattr(self.save_replay, "present") else False:
            return "save_replay"
        if self.replay_info.replay_data:
            return "replay_info"
        return "observation"
    def SerializeToString(self):
        kind = self.WhichOneof("request")
        if kind == "replay_info":
            return b"replay_info:" + self.replay_info.replay_data
        return kind.encode()


RESPONSE_QUEUE = []


class ProtoResponse:
    def __init__(self, response_type=None, **values):
        self.response_type = response_type
        self.error = []
        for key, value in values.items():
            setattr(self, key, value)
    def ParseFromString(self, raw):
        source = RESPONSE_QUEUE.pop(0)
        self.__dict__.update(source.__dict__)
    def WhichOneof(self, _name):
        return self.response_type
    def HasField(self, name):
        return getattr(self, name, None) is not None


class FakeConnection:
    def __init__(self, responses):
        self.responses = list(responses)
        RESPONSE_QUEUE[:] = self.responses
        self.sent = []
    def settimeout(self, _timeout):
        pass
    def send_binary(self, payload):
        self.sent.append(payload)
    def recv(self):
        if not self.responses:
            raise AssertionError("unexpected extra observer request")
        self.responses.pop(0)
        return b"fixture-response"


class TextFrameConnection(FakeConnection):
    def recv(self):
        if not self.responses:
            raise AssertionError("unexpected extra observer request")
        self.responses.pop(0)
        return "malformed text websocket frame"


class MalformedResponse:
    def ParseFromString(self, _raw):
        raise ValueError("malformed observer protobuf fixture")

    def WhichOneof(self, _name):
        return None

    def HasField(self, _name):
        return False


class FakeSc2:
    Request = Request
    Response = ProtoResponse


def observation(status, results=None):
    rows = [
        SimpleNamespace(
            player_id=player_id, result=result,
            HasField=lambda field, p=player_id, r=result: p is not None if field == "player_id" else r is not None,
        )
        for player_id, result in (results or [])
    ]
    payload = SimpleNamespace(player_result=rows)
    return ProtoResponse("observation", status=status, observation=payload)


def replay_info():
    entries = []
    for player_id, result in ((1, 1), (2, 2)):
        player = SimpleNamespace(player_id=player_id, HasField=lambda field, p=player_id: p is not None)
        outcome = SimpleNamespace(result=result, HasField=lambda field, r=result: r is not None)
        entries.append(SimpleNamespace(
            player_info=player, player_result=outcome,
            HasField=lambda field: field in ("player_info", "player_result"),
        ))
    info = SimpleNamespace(
        map_name="fixture-map", game_version="5.0.17",
        player_info=entries,
        HasField=lambda field: field in ("map_name", "game_version"),
    )
    return ProtoResponse("replay_info", replay_info=info)


class ObserverCaptureTests(unittest.TestCase):
    def run_capture(self, responses, **overrides):
        with tempfile.TemporaryDirectory() as directory:
            target = Path(directory) / "capture.SC2Replay"
            args = dict(
                expected_player_ids=[1, 2], expected_map="fixture-map",
                expected_game_version="5.0.17", ended_status=5,
                undecided_result=0, accepted_results=[1, 2, 3],
                replay_path=target, max_replay_bytes=64,
                timeout_seconds=10, request_timeout=1, poll_interval=0,
                monotonic=lambda: 0,
            )
            args.update(overrides)
            result = capture_observer_terminal_replay(
                FakeConnection(responses), FakeSc2, **args
            )
            self.assertEqual(target.read_bytes(), b"replay-fixture")
            return result

    def test_polls_then_captures_and_cross_checks_replay(self):
        result = self.run_capture([
            observation(3),
            observation(5, [(1, 1), (2, 2)]),
            ProtoResponse("save_replay", save_replay=SimpleNamespace(data=b"replay-fixture")),
            replay_info(),
        ])
        self.assertTrue(result["passed"])
        self.assertEqual(result["observer_observation_count"], 2)
        self.assertFalse(result["raw_replay_in_manifest"])
        exchanges = result["protocol_exchanges"]
        self.assertEqual(
            [item["stage"] for item in exchanges],
            ["terminal-observation", "terminal-observation", "save-replay", "replay-info"],
        )
        self.assertTrue(all(item["request_protobuf_base64"] for item in exchanges))
        self.assertTrue(all(item["response_protobuf_base64"] for item in exchanges))
        self.assertTrue(all(item["sent_utc"] and item["received_utc"] for item in exchanges))

    def test_exchange_recorder_preserves_terminal_response_before_validation_failure(self):
        recorded = []
        connection = FakeConnection([observation(5, [(1, 1)])])
        with tempfile.TemporaryDirectory() as directory:
            with self.assertRaisesRegex(EvidenceError, "Missing terminal results"):
                capture_observer_terminal_replay(
                    connection, FakeSc2, expected_player_ids=[1, 2],
                    expected_map="fixture-map", expected_game_version="5.0.17",
                    ended_status=5, undecided_result=0, accepted_results=[1, 2, 3],
                    replay_path=Path(directory) / "invalid.SC2Replay",
                    timeout_seconds=10, request_timeout=1, poll_interval=0,
                    monotonic=lambda: 0, exchange_recorder=recorded.append,
                )
        self.assertEqual(len(recorded), 1)
        self.assertEqual(recorded[0]["stage"], "terminal-observation")
        self.assertTrue(recorded[0]["request_protobuf_base64"])
        self.assertTrue(recorded[0]["response_protobuf_base64"])

    def test_exchange_recorder_preserves_malformed_protobuf_before_rejection(self):
        recorded = []
        connection = FakeConnection([None])
        with self.assertRaisesRegex(ObserverCaptureError, "could not be parsed: ValueError: malformed observer protobuf fixture"):
            capture_observer_terminal_replay(
                connection, SimpleNamespace(Request=Request, Response=MalformedResponse),
                expected_player_ids=[1, 2], expected_map="fixture-map",
                expected_game_version="5.0.17", ended_status=5,
                undecided_result=0, accepted_results=[1, 2, 3],
                replay_path=Path("unused.SC2Replay"), timeout_seconds=10,
                request_timeout=1, poll_interval=0, monotonic=lambda: 0,
                exchange_recorder=recorded.append,
            )
        self.assertEqual(len(recorded), 1)
        self.assertFalse(recorded[0]["response_parse_succeeded"])
        self.assertIn("malformed observer protobuf fixture", recorded[0]["response_parse_error"])
        self.assertTrue(recorded[0]["response_protobuf_base64"])

    def test_exchange_recorder_preserves_text_websocket_frame_payload(self):
        recorded = []
        with self.assertRaisesRegex(
            ObserverCaptureError,
            "could not be parsed: ValueError: malformed observer protobuf fixture",
        ):
            capture_observer_terminal_replay(
                TextFrameConnection([None]),
                SimpleNamespace(Request=Request, Response=MalformedResponse),
                expected_player_ids=[1, 2], expected_map="fixture-map",
                expected_game_version="5.0.17", ended_status=5,
                undecided_result=0, accepted_results=[1, 2, 3],
                replay_path=Path("unused.SC2Replay"), timeout_seconds=10,
                request_timeout=1, poll_interval=0, monotonic=lambda: 0,
                exchange_recorder=recorded.append,
            )
        self.assertEqual(len(recorded), 1)
        self.assertEqual(recorded[0]["response_frame_type"], "text")
        self.assertEqual(recorded[0]["response_payload_encoding"], "utf-8")
        self.assertEqual(
            __import__("base64").b64decode(recorded[0]["response_payload_base64"]),
            b"malformed text websocket frame",
        )

    def test_fails_closed_on_timeout(self):
        clock = iter([0, 0, 2])
        connection = FakeConnection([observation(3)])
        with self.assertRaisesRegex(ObserverCaptureError, "Timed out"):
            capture_observer_terminal_replay(
                connection, FakeSc2, expected_player_ids=[1, 2],
                expected_map="fixture-map", expected_game_version="5.0.17",
                ended_status=5, undecided_result=0, accepted_results=[1, 2, 3],
                replay_path=Path("unused.SC2Replay"), timeout_seconds=1,
                request_timeout=1, poll_interval=0, monotonic=lambda: next(clock),
                sleep=lambda _delay: None,
            )


    def test_cancellation_after_terminal_observation_prevents_replay_request(self):
        cancelled_states = iter([False, True])
        connection = FakeConnection([observation(5, [(1, 1), (2, 2)])])
        with tempfile.TemporaryDirectory() as directory:
            with self.assertRaisesRegex(ObserverCaptureError, "cancelled before SaveReplay"):
                capture_observer_terminal_replay(
                    connection, FakeSc2, expected_player_ids=[1, 2],
                    expected_map="fixture-map", expected_game_version="5.0.17",
                    ended_status=5, undecided_result=0, accepted_results=[1, 2, 3],
                    replay_path=Path(directory) / "cancelled.SC2Replay",
                    timeout_seconds=10, request_timeout=1, poll_interval=0,
                    monotonic=lambda: 0, cancelled=lambda: next(cancelled_states),
                )
        self.assertEqual(len(connection.sent), 1, "Cancellation must prevent SaveReplay.")

    def test_overall_deadline_also_bounds_replay_info_request(self):
        clock = iter([0, 0, 0, 11])
        connection = FakeConnection([
            observation(5, [(1, 1), (2, 2)]),
            ProtoResponse("save_replay", save_replay=SimpleNamespace(data=b"replay-fixture")),
        ])
        with tempfile.TemporaryDirectory() as directory:
            with self.assertRaisesRegex(ObserverCaptureError, "Timed out before ReplayInfo"):
                capture_observer_terminal_replay(
                    connection, FakeSc2, expected_player_ids=[1, 2],
                    expected_map="fixture-map", expected_game_version="5.0.17",
                    ended_status=5, undecided_result=0, accepted_results=[1, 2, 3],
                    replay_path=Path(directory) / "deadline.SC2Replay",
                    timeout_seconds=10, request_timeout=1, poll_interval=0,
                    monotonic=lambda: next(clock),
                )
        self.assertEqual(len(connection.sent), 2, "Expired deadline must prevent ReplayInfo.")

    def test_rejects_oversized_replay_before_persisting(self):
        with tempfile.TemporaryDirectory() as directory:
            target = Path(directory) / "oversize.SC2Replay"
            with self.assertRaisesRegex(ObserverCaptureError, "limit"):
                capture_observer_terminal_replay(
                    FakeConnection([
                        observation(5, [(1, 1), (2, 2)]),
                        ProtoResponse("save_replay", save_replay=SimpleNamespace(data=b"x" * 65)),
                    ]),
                    FakeSc2, expected_player_ids=[1, 2], expected_map="fixture-map",
                    expected_game_version="5.0.17", ended_status=5,
                    undecided_result=0, accepted_results=[1, 2, 3],
                    replay_path=target, max_replay_bytes=64,
                    timeout_seconds=10, request_timeout=1, poll_interval=0,
                    monotonic=lambda: 0,
                )
            self.assertFalse(target.exists())


