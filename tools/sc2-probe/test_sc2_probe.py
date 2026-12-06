import base64
import json
import tempfile
import unittest
from pathlib import Path

from sc2_probe import (
    ProbeConfig, build_create_game_request, build_join_game_request,
    exchange_protocol, evaluate_setup_response, evaluate_version_gate, perform_setup_exchange,
    run_participant_hosted_setup_sequence, run_single_bot_computer_setup_sequence,
    run_probe, capture_post_join_observations, capture_single_player_progression,
    build_step_request, cleanup_processes, evaluate_process_lifecycle,
    parse_args, parse_port_pair, validate_config, write_manifest,
    describe_execution_scope,
)


class ProbeExecutionScopeTests(unittest.TestCase):
    def config(self, *, setup_sequence=False, race_match=False):
        return ProbeConfig(
            executable=Path("SC2.exe"),
            install_dir=Path("SC2"),
            map_path=Path("ProbeMap.SC2Map"),
            output_dir=Path("evidence"),
            expected_version="Base00000",
            base_port=5000,
            startup_timeout=30.0,
            shutdown_timeout=10.0,
            setup_sequence=setup_sequence,
            race_match=race_match,
        )

    def test_race_match_is_explicitly_classified_as_protocol_probe_not_bot_match(self):
        scope = describe_execution_scope(self.config(setup_sequence=True, race_match=True))

        self.assertEqual(scope["mode"], "live-sc2-protocol-probe-vs-computer")
        self.assertFalse(scope["live_sc2_processes_launched"])
        self.assertFalse(scope["singularitybot_runner_launched"])
        self.assertFalse(scope["bot_actions_issued"])
        self.assertFalse(scope["terminal_match_result_captured"])
        self.assertFalse(scope["replay_captured"])
        self.assertFalse(scope["production_supervisor_exercised"])
        self.assertIn("does not launch SingularityBot", scope["note"])

    def test_three_process_setup_is_not_misreported_as_a_bot_runner_match(self):
        scope = describe_execution_scope(self.config(setup_sequence=True))

        self.assertEqual(scope["mode"], "live-sc2-three-process-join-protocol-probe")
        self.assertFalse(scope["singularitybot_runner_launched"])
        self.assertFalse(scope["terminal_match_result_captured"])
        self.assertFalse(scope["replay_captured"])

    def test_bootstrap_scope_does_not_claim_match_evidence(self):
        scope = describe_execution_scope(self.config())

        self.assertEqual(scope["mode"], "sc2-process-bootstrap-only")
        self.assertFalse(scope["singularitybot_runner_launched"])
        self.assertFalse(scope["terminal_match_result_captured"])
        self.assertFalse(scope["replay_captured"])


class ProcessLifecycleGateTests(unittest.TestCase):
    def test_lifecycle_gate_requires_every_process_cleanup_to_be_confirmed(self):
        result = evaluate_process_lifecycle(
            [
                {"role": "observer", "pid": 101, "terminated": True},
                {"role": "player-1", "pid": 202, "error": "Access is denied"},
            ],
            expected_process_count=2,
        )

        self.assertFalse(result["passed"])
        self.assertFalse(result["cleanup_complete"])
        self.assertEqual(result["cleanup_failures"], [
            {"role": "player-1", "pid": 202, "error": "Access is denied"},
        ])
        self.assertEqual(result["observed_process_count"], 2)

    def test_lifecycle_gate_fails_when_cleanup_record_is_missing(self):
        result = evaluate_process_lifecycle(
            [{"role": "observer", "pid": 101, "terminated": True}],
            expected_process_count=2,
        )

        self.assertFalse(result["passed"])
        self.assertFalse(result["cleanup_complete"])
        self.assertEqual(result["observed_process_count"], 1)
        self.assertEqual(result["cleanup_failures"], [])

    def test_lifecycle_gate_rejects_unexpected_exit_even_when_process_is_gone(self):
        result = evaluate_process_lifecycle(
            [{
                "role": "player-1", "pid": 202, "already_exited": True,
                "unexpected_exit_before_cleanup": True, "exit_code": 17,
            }],
            expected_process_count=1,
        )

        self.assertTrue(result["cleanup_complete"])
        self.assertFalse(result["passed"])
        self.assertEqual(result["unexpected_exits_before_cleanup"], [
            {"role": "player-1", "pid": 202, "exit_code": 17},
        ])

    def test_lifecycle_gate_passes_only_after_confirmed_cleanup(self):
        result = evaluate_process_lifecycle(
            [
                {"role": "observer", "pid": 101, "terminated": True},
                {"role": "player-1", "pid": 202, "killed_after_timeout": True},
            ],
            expected_process_count=2,
        )

        self.assertTrue(result["passed"])
        self.assertTrue(result["cleanup_complete"])
        self.assertEqual(result["cleanup_failures"], [])
        self.assertEqual(result["unexpected_exits_before_cleanup"], [])


class ManifestPersistenceTests(unittest.TestCase):
    def test_manifest_write_replaces_complete_json_and_leaves_no_temporary_file(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "evidence.json"

            write_manifest(path, {"status": "captured", "gates": {"probe": {"passed": True}}})

            self.assertEqual(
                json.loads(path.read_text(encoding="utf-8")),
                {"status": "captured", "gates": {"probe": {"passed": True}}},
            )
            self.assertEqual([item.name for item in Path(directory).iterdir()], ["evidence.json"])

    def test_manifest_serialization_failure_preserves_previous_evidence(self):
        from unittest.mock import patch

        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "evidence.json"
            path.write_text('{"status": "previous"}\n', encoding="utf-8")

            with patch("sc2_probe.json.dump", side_effect=TypeError("synthetic serialization failure")):
                with self.assertRaisesRegex(TypeError, "synthetic serialization failure"):
                    write_manifest(path, {"status": "replacement"})

            self.assertEqual(
                json.loads(path.read_text(encoding="utf-8")),
                {"status": "previous"},
            )
            self.assertEqual([item.name for item in Path(directory).iterdir()], ["evidence.json"])



class CleanupProcess:
    def __init__(self, pid, exit_after_signal=False):
        self.pid = pid
        self.returncode = None
        self.exit_after_signal = exit_after_signal
        self.signals = []

    def poll(self):
        return self.returncode

    def send_signal(self, value):
        self.signals.append(value)
        if self.exit_after_signal:
            self.returncode = 0

    def wait(self, timeout):
        if self.returncode is None:
            raise __import__("subprocess").TimeoutExpired("process", timeout)
        return self.returncode


class CleanupProcessTests(unittest.TestCase):
    def test_process_already_exited_before_cleanup_is_marked_unexpected(self):
        process = CleanupProcess(707)
        process.returncode = 17

        outcomes = cleanup_processes(
            [("unexpected-exit", process)], 0.1, platform_name="posix"
        )

        self.assertTrue(outcomes[0]["already_exited"])
        self.assertTrue(outcomes[0]["unexpected_exit_before_cleanup"])
        self.assertEqual(outcomes[0]["exit_code"], 17)

    def test_signal_race_records_already_exited_and_continues_other_processes(self):
        import subprocess
        from unittest.mock import patch

        raced = CleanupProcess(101)
        survivor = CleanupProcess(202)
        calls = []

        def killpg(pid, sig):
            calls.append((pid, sig))
            if pid == raced.pid and sig == __import__("signal").SIGTERM:
                raced.returncode = 0
                raise ProcessLookupError("process exited before signal")
            if pid == survivor.pid and sig == __import__("signal").SIGTERM:
                survivor.returncode = 0
                return
            raise AssertionError("unexpected force-kill")

        with patch("sc2_probe.os.killpg", side_effect=killpg):
            outcomes = cleanup_processes(
                [("raced", raced), ("survivor", survivor)], 0.1, platform_name="posix"
            )

        self.assertEqual([item["role"] for item in outcomes], ["survivor", "raced"])
        self.assertTrue(outcomes[0]["terminated"])
        self.assertTrue(outcomes[1]["already_exited"])
        self.assertIn("graceful_signal_error", outcomes[1])
        self.assertEqual(calls, [
            (survivor.pid, __import__("signal").SIGTERM),
            (raced.pid, __import__("signal").SIGTERM),
        ])

    def test_force_kill_race_records_process_that_exited_after_timeout(self):
        import signal
        from unittest.mock import patch

        process = CleanupProcess(404)

        def killpg(pid, sig):
            if sig == signal.SIGTERM:
                return
            if sig == signal.SIGKILL:
                process.returncode = 0
                raise ProcessLookupError("process exited before force kill")
            raise AssertionError("unexpected signal")

        with patch("sc2_probe.os.killpg", side_effect=killpg):
            outcomes = cleanup_processes(
                [("late-exit", process)], 0.1, platform_name="posix"
            )

        self.assertTrue(outcomes[0]["already_exited"])
        self.assertIn("force_signal_error", outcomes[0])
        self.assertEqual(outcomes[0]["exit_code"], 0)


    def test_signal_error_while_process_remains_alive_attempts_force_kill(self):
        import signal
        from unittest.mock import patch

        process = CleanupProcess(303)

        def killpg(pid, sig):
            if sig == signal.SIGTERM:
                raise PermissionError("graceful signal denied")
            if sig == signal.SIGKILL:
                process.returncode = -9
                return
            raise AssertionError("unexpected signal")

        with patch("sc2_probe.os.killpg", side_effect=killpg):
            outcomes = cleanup_processes(
                [("blocked", process)], 0.1, platform_name="posix"
            )

        self.assertTrue(outcomes[0]["force_killed_after_signal_error"])
        self.assertEqual(outcomes[0]["exit_code"], -9)
        self.assertNotIn("error", outcomes[0])


    def test_windows_cleanup_uses_taskkill_process_tree_fallback(self):
        import signal
        import subprocess
        from unittest.mock import patch

        process = CleanupProcess(505)
        calls = []

        def taskkill(command, **kwargs):
            calls.append((command, kwargs))
            process.returncode = 0
            return subprocess.CompletedProcess(command, 0, b"", b"")

        with patch.object(signal, "CTRL_BREAK_EVENT", 1, create=True):
            with patch("sc2_probe.subprocess.run", side_effect=taskkill):
                outcomes = cleanup_processes(
                    [("windows-tree", process)], 0.1, platform_name="nt"
                )

        self.assertEqual(len(calls), 1)
        self.assertEqual(
            calls[0][0],
            ["taskkill", "/PID", "505", "/T", "/F"],
        )
        self.assertTrue(calls[0][1]["check"] is False)
        self.assertTrue(outcomes[0]["killed_after_timeout"])
        self.assertEqual(outcomes[0]["exit_code"], 0)

    def test_windows_cleanup_fails_closed_when_taskkill_fails(self):
        import signal
        import subprocess
        from unittest.mock import patch

        process = CleanupProcess(606)

        def taskkill(command, **kwargs):
            return subprocess.CompletedProcess(command, 128, b"", b"Access is denied")

        with patch.object(signal, "CTRL_BREAK_EVENT", 1, create=True):
            with patch("sc2_probe.subprocess.run", side_effect=taskkill):
                outcomes = cleanup_processes(
                    [("windows-tree-denied", process)], 0.1, platform_name="nt"
                )

        self.assertFalse(outcomes[0].get("killed_after_timeout", False))
        self.assertFalse(outcomes[0].get("force_killed_after_signal_error", False))
        self.assertIn("taskkill failed with exit code 128", outcomes[0]["error"])
        self.assertIn("Access is denied", outcomes[0]["error"])
        self.assertIsNone(outcomes[0]["exit_code"])


class FakeRequest:
    id = None

    def HasField(self, name):
        return name == "id" and self.id is not None

    def WhichOneof(self, name):
        return "ping" if name == "request" else None

    def SerializeToString(self):
        return b"request-ping"


class FakeResponse:
    def __init__(self):
        self.payload = None
        self.id = None

    def HasField(self, name):
        return name == "id" and self.id is not None

    def ParseFromString(self, payload):
        self.payload = json.loads(payload.decode("utf-8"))

    def WhichOneof(self, name):
        return self.payload.get("type") if name == "response" else None


class FakeSocket:
    def __init__(self, response):
        self.response = response
        self.timeout = None
        self.sent = None

    def settimeout(self, timeout):
        self.timeout = timeout

    def send_binary(self, payload):
        self.sent = payload

    def recv(self):
        return self.response


class QueuedFakeSocket:
    def __init__(self, responses):
        self.responses = list(responses)
        self.sent = []
        self.timeout = None

    def settimeout(self, timeout):
        self.timeout = timeout

    def send_binary(self, payload):
        self.sent.append(payload)

    def recv(self):
        return self.responses.pop(0)


class ParticipantHostedSetupSequenceTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        from s2clientprotocol import common_pb2, sc2api_pb2
        cls.protocol = sc2api_pb2
        cls.terran = common_pb2.Terran
        cls.zerg = common_pb2.Zerg

    def response(self, payload_name, player_id=None, error=None):
        response = self.protocol.Response()
        payload = getattr(response, payload_name)
        if player_id is not None:
            payload.player_id = player_id
        if error is not None:
            payload.error = error
        else:
            payload.SetInParent()
        return response.SerializeToString()

    def setup_inputs(self):
        return {
            "observer": QueuedFakeSocket([self.response("join_game", player_id=0)]),
            "player-1": QueuedFakeSocket([
                self.response("create_game"),
                self.response("join_game", player_id=1),
            ]),
            "player-2": QueuedFakeSocket([self.response("join_game", player_id=2)]),
        }

    def port_set(self):
        return {"server_ports": (5002, 5003), "client_ports": ((5004, 5005),)}

    def test_runner_contract_sequence_records_participant_a_create_and_observer_last(self):
        connections = self.setup_inputs()
        manifest = {"protocol_exchanges": [], "gates": {}}
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "evidence.json"
            result = run_participant_hosted_setup_sequence(
                connections, self.protocol, map_path="trusted/test.SC2Map",
                observed_player_id=None,
                player_races={"player-1": self.terran, "player-2": self.zerg},
                port_set=self.port_set(), timeout=2.0,
                manifest=manifest, manifest_path=path,
            )
            saved = json.loads(path.read_text(encoding="utf-8"))
        self.assertTrue(result["passed"])
        self.assertEqual(
            [(event["role"], event["request_type"]) for event in saved["protocol_exchanges"]],
            [("participant-a", "create_game"), ("participant-a", "join_game"),
             ("participant-b", "join_game"), ("observer", "join_game")],
        )
        self.assertEqual(len(connections["observer"].sent), 1)
        self.assertEqual(len(connections["player-1"].sent), 2)
        self.assertEqual(len(connections["player-2"].sent), 1)
        create = self.protocol.Request.FromString(connections["player-1"].sent[0])
        player_one = self.protocol.Request.FromString(connections["player-1"].sent[1])
        player_two = self.protocol.Request.FromString(connections["player-2"].sent[0])
        self.assertEqual(create.WhichOneof("request"), "create_game")
        observer_join = self.protocol.Request.FromString(connections["observer"].sent[0])
        self.assertEqual(observer_join.join_game.WhichOneof("participation"), "observed_player_id")
        self.assertEqual(player_one.join_game.server_ports, player_two.join_game.server_ports)
        self.assertEqual(list(player_one.join_game.client_ports), list(player_two.join_game.client_ports))
        self.assertEqual(saved["setup_sequence"]["inputs"]["observed_player_id"], 1)
        self.assertEqual(saved["setup_sequence"]["inputs"]["shared_port_set_layout"]["server_ports"], [5002, 5003])
        self.assertEqual(saved["gates"]["setup_player_identity"]["derived_observed_player_id"], 1)
        self.assertFalse(saved["gates"]["setup_player_identity"]["observed_player_id_semantics_validated"])
        self.assertFalse(saved["gates"]["setup_player_identity"]["observer_perspective_validated"])
        self.assertTrue(saved["gates"]["setup_player_identity"]["observer_join_acknowledged"])
        observer_join = self.protocol.Request.FromString(connections["observer"].sent[0])
        self.assertEqual(observer_join.join_game.observed_player_id, 1)

    def test_configured_observer_target_must_match_participant_a_join_ack(self):
        connections = self.setup_inputs()
        manifest = {"protocol_exchanges": [], "gates": {}}
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "evidence.json"
            with self.assertRaisesRegex(RuntimeError, "Observer target mismatch"):
                run_participant_hosted_setup_sequence(
                    connections, self.protocol, map_path="trusted/test.SC2Map",
                    observed_player_id=0,
                    player_races={"player-1": self.terran, "player-2": self.zerg},
                    port_set=self.port_set(), timeout=2.0,
                    manifest=manifest, manifest_path=path,
                )
            saved = json.loads(path.read_text(encoding="utf-8"))
        self.assertFalse(saved["gates"]["setup_player_identity"]["passed"])
        self.assertEqual(len(connections["observer"].sent), 0)

    def test_duplicate_player_ids_fail_after_both_player_joins(self):
        connections = self.setup_inputs()
        connections["player-2"] = QueuedFakeSocket([self.response("join_game", player_id=1)])
        manifest = {"protocol_exchanges": [], "gates": {}}
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "evidence.json"
            with self.assertRaisesRegex(RuntimeError, "duplicate player IDs"):
                run_participant_hosted_setup_sequence(
                    connections, self.protocol, map_path="trusted/test.SC2Map",
                    observed_player_id=0,
                    player_races={"player-1": self.terran, "player-2": self.zerg},
                    port_set=self.port_set(), timeout=2.0,
                    manifest=manifest, manifest_path=path,
                )
            saved = json.loads(path.read_text(encoding="utf-8"))
        self.assertFalse(saved["gates"]["setup_player_identity"]["passed"])
        self.assertEqual(saved["gates"]["setup_player_identity"]["player_ids"], {"participant-a": 1, "participant-b": 1})
        self.assertFalse(saved["setup_sequence"]["passed"])

    def test_observer_join_failure_is_persisted_after_participant_joins(self):
        connections = self.setup_inputs()
        failed_observer_join = self.protocol.Response()
        failed_observer_join.join_game.error = self.protocol.ResponseJoinGame.FeatureUnsupported
        connections["observer"] = QueuedFakeSocket([failed_observer_join.SerializeToString()])
        manifest = {"protocol_exchanges": [], "gates": {}}
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "evidence.json"
            with self.assertRaises(RuntimeError):
                run_participant_hosted_setup_sequence(
                    connections, self.protocol, map_path="trusted/test.SC2Map",
                    observed_player_id=1,
                    player_races={"player-1": self.terran, "player-2": self.zerg},
                    port_set=self.port_set(), timeout=2.0,
                    manifest=manifest, manifest_path=path,
                )
            saved = json.loads(path.read_text(encoding="utf-8"))
        self.assertFalse(saved["setup_sequence"]["passed"])
        self.assertEqual(len(saved["protocol_exchanges"]), 4)
        self.assertEqual(saved["protocol_exchanges"][-1]["setup_gate"]["payload_error_name"], "FeatureUnsupported")
        self.assertEqual(len(connections["player-1"].sent), 2)
        self.assertEqual(len(connections["player-2"].sent), 1)


class ProtocolTransportTests(unittest.TestCase):
    def test_exchange_records_types_timeout_timestamps_and_raw_protobuf(self):
        socket = FakeSocket(b'{"type":"ping"}')
        response, event = exchange_protocol(
            socket, FakeRequest(), FakeResponse(), "ping", 2.5
        )
        self.assertEqual(response.payload["type"], "ping")
        self.assertEqual(socket.timeout, 2.5)
        self.assertEqual(socket.sent, b"request-ping")
        self.assertEqual(event["request_type"], "ping")
        self.assertIsNone(event["request_id"])
        self.assertIsNone(event["response_id"])
        self.assertEqual(event["response_type"], "ping")
        self.assertTrue(event["response_type_matches"])
        self.assertEqual(
            base64.b64decode(event["request_protobuf_base64"]), b"request-ping"
        )
        self.assertTrue(event["sent_utc"])
        self.assertTrue(event["received_utc"])

    def test_exchange_captures_optional_envelope_ids_without_requiring_them(self):
        socket = FakeSocket(b'{"type":"ping"}')
        request = FakeRequest()
        request.id = 41
        response = FakeResponse()
        response.id = 41
        _, event = exchange_protocol(socket, request, response, "ping", 1.0)
        self.assertEqual(event["request_id"], 41)
        self.assertEqual(event["response_id"], 41)

    def test_exchange_preserves_malformed_response_bytes_for_audit(self):
        class MalformedResponse(FakeResponse):
            def ParseFromString(self, payload):
                raise ValueError("malformed protobuf fixture")

        socket = FakeSocket(b"\\xff\\x00malformed")
        response, event = exchange_protocol(
            socket, FakeRequest(), MalformedResponse(), "ping", 1.0
        )
        self.assertIsNone(event["response_type"])
        self.assertFalse(event["response_parse_succeeded"])
        self.assertIn("malformed protobuf fixture", event["response_parse_error"])
        self.assertEqual(
            base64.b64decode(event["response_protobuf_base64"]),
            b"\\xff\\x00malformed",
        )

    def test_setup_gate_persists_malformed_response_bytes_before_rejection(self):
        class MalformedResponse(FakeResponse):
            def ParseFromString(self, payload):
                raise ValueError("malformed setup protobuf fixture")

        socket = FakeSocket(b"malformed-wire-bytes")
        manifest = {"protocol_exchanges": [], "gates": {}}
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "evidence.json"
            with self.assertRaisesRegex(RuntimeError, "setup gate 'setup_join' failed"):
                perform_setup_exchange(
                    socket, FakeRequest(), MalformedResponse(), "join_game", 1.0,
                    role="observer", gate_name="setup_join", manifest=manifest,
                    manifest_path=path,
                )
            saved = json.loads(path.read_text(encoding="utf-8"))
        event = saved["protocol_exchanges"][0]
        self.assertFalse(event["setup_gate"]["passed"])
        self.assertIn("malformed setup protobuf fixture", event["response_parse_error"])
        self.assertEqual(
            base64.b64decode(event["response_protobuf_base64"]),
            b"malformed-wire-bytes",
        )

    def test_exchange_preserves_text_websocket_frame_payload(self):
        text_payload = '{"type":"ping"}'
        socket = FakeSocket(text_payload)
        response, event = exchange_protocol(
            socket, FakeRequest(), FakeResponse(), "ping", 1.0
        )
        self.assertEqual(response.payload["type"], "ping")
        self.assertEqual(event["response_frame_type"], "text")
        self.assertEqual(event["response_payload_encoding"], "utf-8")
        self.assertEqual(
            base64.b64decode(event["response_payload_base64"]),
            text_payload.encode("utf-8"),
        )
        self.assertEqual(
            base64.b64decode(event["response_protobuf_base64"]),
            text_payload.encode("utf-8"),
        )

    def test_exchange_preserves_unexpected_response_type_for_audit(self):
        socket = FakeSocket(b'{"type":"create_game"}')
        response, event = exchange_protocol(
            socket, FakeRequest(), FakeResponse(), "ping", 1.0
        )
        self.assertEqual(response.payload["type"], "create_game")
        self.assertEqual(event["response_type"], "create_game")
        self.assertEqual(event["expected_response_type"], "ping")
        self.assertFalse(event["response_type_matches"])
        self.assertEqual(
            base64.b64decode(event["response_protobuf_base64"]),
            b'{"type":"create_game"}',
        )


class DescriptorBackedRequestBuilderTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        from s2clientprotocol import common_pb2, sc2api_pb2
        cls.protocol = sc2api_pb2
        cls.terran_race = common_pb2.Terran

    def test_create_game_uses_local_map_and_explicit_participant_count(self):
        request = build_create_game_request(
            self.protocol, "/trusted/maps/test.SC2Map", 2, random_seed=7
        )
        self.assertEqual(request.WhichOneof("request"), "create_game")
        self.assertEqual(request.create_game.local_map.map_path, "/trusted/maps/test.SC2Map")
        self.assertEqual(len(request.create_game.player_setup), 2)
        self.assertTrue(all(
            setup.type == self.protocol.Participant
            for setup in request.create_game.player_setup
        ))
        self.assertEqual(request.create_game.random_seed, 7)
        self.assertFalse(request.create_game.realtime)

    def test_create_game_supports_one_participant_and_explicit_computer_race(self):
        from s2clientprotocol import common_pb2
        request = build_create_game_request(
            self.protocol,
            "/trusted/maps/test.SC2Map",
            1,
            computer_races=(common_pb2.Protoss,),
            computer_difficulty=self.protocol.Medium,
            computer_ai_build=self.protocol.Macro,
        )
        setups = request.create_game.player_setup
        self.assertEqual(len(setups), 2)
        self.assertEqual(setups[0].type, self.protocol.Participant)
        self.assertEqual(setups[1].type, self.protocol.Computer)
        self.assertEqual(setups[1].race, common_pb2.Protoss)
        self.assertEqual(setups[1].difficulty, self.protocol.Medium)
        self.assertEqual(setups[1].ai_build, self.protocol.Macro)

    def test_create_game_requires_explicit_computer_difficulty(self):
        from s2clientprotocol import common_pb2
        with self.assertRaisesRegex(ValueError, "explicit difficulty"):
            build_create_game_request(
                self.protocol,
                "/trusted/maps/test.SC2Map",
                1,
                computer_races=(common_pb2.Terran,),
            )

    def test_join_player_and_observer_modes_use_distinct_oneof_fields(self):
        player = build_join_game_request(
            self.protocol, race=self.terran_race,
            server_ports=(5002, 5003), client_ports=((5004, 5005),),
        )
        observer = build_join_game_request(
            self.protocol, observed_player_id=0,
        )
        self.assertEqual(player.WhichOneof("request"), "join_game")
        self.assertEqual(player.join_game.WhichOneof("participation"), "race")
        self.assertEqual(player.join_game.race, self.terran_race)
        self.assertEqual(player.join_game.server_ports.game_port, 5002)
        self.assertEqual(
            [(p.game_port, p.base_port) for p in player.join_game.client_ports],
            [(5004, 5005)],
        )
        self.assertEqual(observer.join_game.WhichOneof("participation"), "observed_player_id")
        self.assertEqual(observer.join_game.observed_player_id, 0)
        self.assertFalse(observer.join_game.HasField("server_ports"))
        self.assertEqual(len(observer.join_game.client_ports), 0)

    def test_join_builder_rejects_ambiguous_participation_and_overlapping_ports(self):
        with self.assertRaises(ValueError):
            build_join_game_request(self.protocol)
        with self.assertRaises(ValueError):
            build_join_game_request(
                self.protocol, race=self.terran_race,
                server_ports=(5002, 5003), client_ports=((5003, 5004),),
            )

    def test_create_game_rejects_invalid_inputs(self):
        with self.assertRaises(ValueError):
            build_create_game_request(self.protocol, " ", 2)
        with self.assertRaises(ValueError):
            build_create_game_request(self.protocol, "map.SC2Map", 0)


class DescriptorBackedSetupResponseTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        from s2clientprotocol import sc2api_pb2
        cls.protocol = sc2api_pb2

    def test_create_game_response_rejects_payload_error(self):
        response = self.protocol.Response()
        response.create_game.error = self.protocol.ResponseCreateGame.MultiplayerUnsupported
        result = evaluate_setup_response(response, "create_game")
        self.assertFalse(result["passed"])
        self.assertEqual(result["payload_error_name"], "MultiplayerUnsupported")

    def test_join_game_requires_player_id_acknowledgement(self):
        response = self.protocol.Response()
        response.join_game.SetInParent()
        self.assertFalse(evaluate_setup_response(response, "join_game")["passed"])
        response.join_game.player_id = 2
        result = evaluate_setup_response(response, "join_game")
        self.assertTrue(result["passed"])
        self.assertEqual(result["join_player_id"], 2)

    def test_failed_setup_exchange_is_persisted_before_gate_raises(self):
        request = self.protocol.Request()
        request.create_game.SetInParent()
        response = self.protocol.Response()
        response.create_game.error = self.protocol.ResponseCreateGame.MultiplayerUnsupported
        response_bytes = response.SerializeToString()
        socket = FakeSocket(response_bytes)
        manifest = {"gates": {}, "protocol_exchanges": []}
        with tempfile.TemporaryDirectory() as directory:
            evidence_path = Path(directory) / "evidence.json"
            with self.assertRaises(RuntimeError):
                perform_setup_exchange(
                    socket, request, self.protocol.Response(), "create_game", 1.0,
                    role="observer", gate_name="create_game",
                    manifest=manifest, manifest_path=evidence_path,
                )
            saved = json.loads(evidence_path.read_text(encoding="utf-8"))
        self.assertFalse(saved["gates"]["create_game"]["passed"])
        self.assertEqual(len(saved["protocol_exchanges"]), 1)
        event = saved["protocol_exchanges"][0]
        self.assertEqual(event["role"], "observer")
        self.assertEqual(
            base64.b64decode(event["response_protobuf_base64"]), response_bytes
        )
        self.assertEqual(
            event["setup_gate"]["payload_error_name"], "MultiplayerUnsupported"
        )

    def test_envelope_errors_and_wrong_response_type_fail_closed(self):
        response = self.protocol.Response()
        response.create_game.SetInParent()
        response.error.append("setup warning/error reported by server")
        self.assertFalse(evaluate_setup_response(response, "create_game")["passed"])
        clean = self.protocol.Response()
        clean.ping.SetInParent()
        self.assertFalse(evaluate_setup_response(clean, "create_game")["passed"])



class ProbePreflightTests(unittest.TestCase):
    def test_setup_sequence_is_separately_opt_in(self):
        self.assertFalse(parse_args([]).setup_sequence)
        self.assertTrue(parse_args(["--setup-sequence"]).setup_sequence)

    def test_progression_steps_are_explicitly_opt_in(self):
        self.assertEqual(parse_args([]).progression_steps, 0)
        self.assertEqual(parse_args(["--progression-steps", "8"]).progression_steps, 8)

    def test_race_match_cli_requires_explicit_opponent_inputs(self):
        args = parse_args([
            "--race-match", "--bot-race", "1", "--computer-race", "2",
            "--computer-difficulty", "3", "--observed-player-id", "0",
            "--server-ports", "5100,5101",
        ])
        self.assertTrue(args.race_match)
        self.assertEqual(args.bot_race, 1)
        self.assertEqual(args.computer_race, 2)
        self.assertEqual(args.computer_difficulty, 3)

    def test_race_match_preflight_uses_two_listeners_and_explicit_setup(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            executable = root / "SC2.exe"
            install = root / "install"
            map_path = root / "map.SC2Map"
            executable.write_bytes(b"")
            install.mkdir()
            map_path.write_bytes(b"map")
            base = dict(
                executable=executable, install_dir=install, map_path=map_path,
                output_dir=root / "out", expected_version="5.0.17", base_port=5000,
                startup_timeout=30, shutdown_timeout=10, setup_sequence=True,
                race_match=True, observed_player_id=0, bot_race=1,
                computer_race=2, computer_difficulty=3,
                port_set={"server_ports": (5100, 5101), "client_ports": ((5102, 5103),)},
            )
            self.assertFalse(validate_config(ProbeConfig(**base)))
            base["computer_difficulty"] = None
            self.assertTrue(any("Computer difficulty" in error for error in validate_config(ProbeConfig(**base))))

    def test_explicit_port_pair_parser_rejects_ambiguous_or_invalid_values(self):
        self.assertEqual(parse_port_pair("5002, 5003"), (5002, 5003))
        for value in ("5002", "5002,5002", "0,5003", "5002,70000", "a,5003"):
            with self.subTest(value=value), self.assertRaises(Exception):
                parse_port_pair(value)

    def test_setup_sequence_preflight_requires_all_explicit_inputs_and_disjoint_ports(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            executable = root / "SC2.exe"
            install = root / "install"
            map_path = root / "map.SC2Map"
            executable.write_bytes(b"")
            install.mkdir()
            map_path.write_bytes(b"map")
            base = dict(
                executable=executable, install_dir=install, map_path=map_path,
                output_dir=root / "out", expected_version="5.0.17", base_port=5000,
                startup_timeout=30, shutdown_timeout=10, setup_sequence=True,
            )
            missing = validate_config(ProbeConfig(**base))
            self.assertTrue(any("races for both players" in error for error in missing))
            valid = dict(
                **base, observed_player_id=None,
                player_races={"player-1": 1, "player-2": 2},
                port_set={"server_ports": (5100, 5101), "client_ports": ((5102, 5103), (5104, 5105))},
            )
            self.assertFalse(validate_config(ProbeConfig(**valid)))
            valid["port_set"]["client_ports"] = ((5101, 5103),)
            self.assertTrue(any("overlap" in error for error in validate_config(ProbeConfig(**valid))))

    def test_execution_is_opt_in(self):
        args = parse_args([])
        self.assertFalse(args.execute)

    def test_run_probe_records_missing_map_preflight_without_hashing_missing_file(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            output = root / "out"
            config = ProbeConfig(
                executable=root / "missing.exe",
                install_dir=root / "missing-install",
                map_path=root / "missing-map.SC2Map",
                output_dir=output,
                expected_version="5.0.17",
                base_port=5000,
                startup_timeout=30,
                shutdown_timeout=10,
            )
            self.assertEqual(run_probe(config), 2)
            evidence = json.loads((output / "evidence.json").read_text(encoding="utf-8"))
            self.assertFalse(evidence["map"]["exists"])
            self.assertNotIn("sha256", evidence["map"])
            self.assertFalse(evidence["gates"]["preflight"]["passed"])

    def test_missing_paths_fail_preflight(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            config = ProbeConfig(
                executable=root / "missing.exe",
                install_dir=root / "missing-install",
                map_path=root / "missing-map.SC2Map",
                output_dir=root / "out",
                expected_version="5.0.17",
                base_port=5000,
                startup_timeout=30,
                shutdown_timeout=10,
            )
            errors = validate_config(config)
            self.assertTrue(any("SC2 executable" in error for error in errors))
            self.assertTrue(any("installation directory" in error for error in errors))
            self.assertTrue(any("Trusted map" in error for error in errors))

    def test_invalid_port_and_timeouts_fail_preflight(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            executable = root / "SC2.exe"
            install = root / "install"
            map_path = root / "map.SC2Map"
            executable.write_bytes(b"")
            install.mkdir()
            map_path.write_bytes(b"map")
            config = ProbeConfig(
                executable=executable,
                install_dir=install,
                map_path=map_path,
                output_dir=root / "out",
                expected_version="5.0.17",
                base_port=65533,
                startup_timeout=0,
                shutdown_timeout=-1,
            )
            errors = validate_config(config)
            self.assertTrue(any("Base port" in error for error in errors))
            self.assertTrue(any("timeouts" in error for error in errors))

    def test_version_gate_requires_all_processes_to_match_one_complete_build(self):
        protocol = {
            "observer": {
                "game_version": "5.0.17.12345",
                "data_version": "abc",
                "data_build": 12345,
                "base_build": 12345,
            },
            "player-1": {
                "game_version": "5.0.17.12345",
                "data_version": "abc",
                "data_build": 12345,
                "base_build": 12345,
            },
            "player-2": {
                "game_version": "5.0.17.12345",
                "data_version": "abc",
                "data_build": 12345,
                "base_build": 12345,
            },
        }
        result = evaluate_version_gate(protocol, "5.0.17")
        self.assertTrue(result["passed"])
        self.assertTrue(result["all_processes_report_same_complete_build"])
        self.assertEqual(result["process_count"], 3)

    def test_version_gate_rejects_mixed_data_builds(self):
        protocol = {
            "observer": {
                "game_version": "5.0.17.12345",
                "data_version": "abc",
                "data_build": 12345,
                "base_build": 12345,
            },
            "player-1": {
                "game_version": "5.0.17.12345",
                "data_version": "abc",
                "data_build": 12345,
                "base_build": 12345,
            },
            "player-2": {
                "game_version": "5.0.17.12345",
                "data_version": "def",
                "data_build": 12346,
                "base_build": 12345,
            },
        }
        result = evaluate_version_gate(protocol, "5.0.17")
        self.assertFalse(result["passed"])
        self.assertTrue(result["all_processes_match_expected_game_version"])
        self.assertFalse(result["all_processes_report_same_complete_build"])

    def test_version_gate_rejects_incomplete_build_metadata(self):
        protocol = {
            "observer": {
                "game_version": "5.0.17.12345",
                "data_version": "abc",
                "data_build": 12345,
                "base_build": 12345,
            },
            "player-1": {
                "game_version": "5.0.17.12345",
                "data_version": "abc",
                "data_build": 12345,
                "base_build": 12345,
            },
            "player-2": {
                "game_version": "5.0.17.12345",
                "data_version": "",
                "data_build": 12345,
                "base_build": 12345,
            },
        }
        result = evaluate_version_gate(protocol, "5.0.17")
        self.assertFalse(result["passed"])
        self.assertFalse(result["all_processes_report_same_complete_build"])


class SingleBotComputerSetupSequenceTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        from s2clientprotocol import common_pb2, sc2api_pb2
        cls.protocol = sc2api_pb2
        cls.terran = common_pb2.Terran
        cls.zerg = common_pb2.Zerg

    def response(self, kind, player_id=None, error=None):
        response = self.protocol.Response()
        payload = getattr(response, kind)
        payload.SetInParent()
        if player_id is not None:
            payload.player_id = player_id
        if error is not None:
            payload.error = error
        return response.SerializeToString()

    def test_observer_creates_one_bot_one_computer_and_bot_joins(self):
        observer = QueuedFakeSocket([
            self.response("create_game"),
            self.response("join_game", player_id=0),
        ])
        bot = QueuedFakeSocket([self.response("join_game", player_id=1)])
        manifest = {"gates": {}, "protocol_exchanges": []}
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "evidence.json"
            result = run_single_bot_computer_setup_sequence(
                {"observer": observer, "player-1": bot}, self.protocol,
                map_path="/trusted/maps/test.SC2Map",
                observed_player_id=0,
                bot_race=self.terran,
                computer_race=self.zerg,
                computer_difficulty=self.protocol.Medium,
                computer_ai_build=self.protocol.Macro,
                port_set={"server_ports": (5100, 5101), "client_ports": ((5102, 5103),)},
                timeout=2.0, manifest=manifest, manifest_path=path,
            )
            self.assertTrue(result["passed"])
            self.assertEqual(result["strategy"], "observer-hosted-single-participant-vs-computer-protocol-probe")
            self.assertFalse(result["singularitybot_runner_launched"])
            create = self.protocol.Request()
            create.ParseFromString(observer.sent[0])
            setups = create.create_game.player_setup
            self.assertEqual(len(setups), 2)
            self.assertEqual([item.type for item in setups], [self.protocol.Participant, self.protocol.Computer])
            self.assertEqual(setups[1].race, self.zerg)
            self.assertEqual(setups[1].difficulty, self.protocol.Medium)
            join = self.protocol.Request()
            join.ParseFromString(bot.sent[0])
            self.assertEqual(join.join_game.race, self.terran)
            self.assertEqual(join.join_game.server_ports.game_port, 5100)
            self.assertTrue(manifest["gates"]["setup_player_identity"]["passed"])
            self.assertEqual(len(manifest["protocol_exchanges"]), 3)
            self.assertTrue(json.loads(path.read_text(encoding="utf-8"))["setup_sequence"]["passed"])

    def test_computer_setup_failure_is_persisted_before_raise(self):
        observer = QueuedFakeSocket([
            self.response(
                "create_game",
                error=self.protocol.ResponseCreateGame.MultiplayerUnsupported,
            ),
        ])
        bot = QueuedFakeSocket([])
        manifest = {"gates": {}, "protocol_exchanges": []}
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "evidence.json"
            with self.assertRaisesRegex(RuntimeError, "setup_create_game"):
                run_single_bot_computer_setup_sequence(
                    {"observer": observer, "player-1": bot}, self.protocol,
                    map_path="/trusted/maps/test.SC2Map",
                    observed_player_id=0,
                    bot_race=self.terran,
                    computer_race=self.zerg,
                    computer_difficulty=self.protocol.Medium,
                    computer_ai_build=None,
                    port_set={"server_ports": (5100, 5101)},
                    timeout=2.0, manifest=manifest, manifest_path=path,
                )
            saved = json.loads(path.read_text(encoding="utf-8"))
            self.assertFalse(saved["gates"]["setup_create_game"]["passed"])
            self.assertEqual(len(saved["protocol_exchanges"]), 1)
            self.assertEqual(len(bot.sent), 0)



class SinglePlayerProgressionTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        from s2clientprotocol import sc2api_pb2
        cls.protocol = sc2api_pb2

    def test_step_request_is_bounded_and_sets_count(self):
        request = build_step_request(self.protocol, 3)
        self.assertEqual(request.WhichOneof("request"), "step")
        self.assertEqual(request.step.count, 3)
        for count in (0, 1001):
            with self.subTest(count=count), self.assertRaises(ValueError):
                build_step_request(self.protocol, count)

    def test_observer_records_strictly_increasing_game_loops(self):
        def response(kind, game_loop=None):
            item = self.protocol.Response()
            if kind == "step":
                item.step.simulation_loop = game_loop
            else:
                observation = item.observation.observation
                observation.game_loop = game_loop
                observation.raw_data.SetInParent()
            return item.SerializeToString()

        player = QueuedFakeSocket([response("step", 1), response("step", 2)])
        observer = QueuedFakeSocket([
            response("observation", 1), response("observation", 2),
        ])
        manifest = {"protocol_exchanges": [], "gates": {}}
        with tempfile.TemporaryDirectory() as directory:
            result = capture_single_player_progression(
                {"observer": observer, "player-1": player}, self.protocol,
                steps=2, timeout=2.0, manifest=manifest,
                manifest_path=Path(directory) / "evidence.json",
            )
            self.assertTrue(result["passed"])
            self.assertTrue(result["monotonic_game_loop_progression"])
            self.assertEqual([x["game_loop"] for x in result["samples"]], [1, 2])
            self.assertFalse(result["singularitybot_runner_launched"])
            self.assertFalse(result["bot_actions_issued"])
            self.assertEqual(len(player.sent), 2)
            self.assertEqual(len(observer.sent), 2)
            for payload in player.sent:
                request = self.protocol.Request()
                request.ParseFromString(payload)
                self.assertEqual(request.WhichOneof("request"), "step")
                self.assertEqual(request.step.count, 1)
            persisted = json.loads((Path(directory) / "evidence.json").read_text(encoding="utf-8"))
            self.assertTrue(persisted["gates"]["progression_capture"]["passed"])
            self.assertEqual(len(persisted["protocol_exchanges"]), 4)

    def test_non_increasing_observer_samples_fail_closed(self):
        def response(kind, game_loop):
            item = self.protocol.Response()
            if kind == "step":
                item.step.simulation_loop = game_loop
            else:
                item.observation.observation.game_loop = game_loop
                item.observation.observation.raw_data.SetInParent()
            return item.SerializeToString()

        player = QueuedFakeSocket([response("step", 4), response("step", 5)])
        observer = QueuedFakeSocket([
            response("observation", 4), response("observation", 4),
        ])
        manifest = {"protocol_exchanges": [], "gates": {}}
        with tempfile.TemporaryDirectory() as directory:
            with self.assertRaisesRegex(RuntimeError, "strictly increase"):
                capture_single_player_progression(
                    {"observer": observer, "player-1": player}, self.protocol,
                    steps=2, timeout=2.0, manifest=manifest,
                    manifest_path=Path(directory) / "evidence.json",
                )
            self.assertFalse(manifest["gates"]["progression_capture"]["passed"])
            self.assertEqual(len(manifest["protocol_exchanges"]), 4)

    def test_ended_match_cannot_pass_partial_requested_progression(self):
        def response(kind, game_loop, ended=False):
            item = self.protocol.Response()
            if kind == "step":
                item.step.simulation_loop = game_loop
            else:
                item.observation.observation.game_loop = game_loop
                item.observation.observation.raw_data.SetInParent()
                if ended:
                    item.status = self.protocol.ended
            return item.SerializeToString()

        player = QueuedFakeSocket([response("step", 1), response("step", 2)])
        observer = QueuedFakeSocket([response("observation", 1, ended=True)])
        manifest = {"protocol_exchanges": [], "gates": {}}
        with tempfile.TemporaryDirectory() as directory:
            with self.assertRaisesRegex(RuntimeError, "captured 1 of 2"):
                capture_single_player_progression(
                    {"observer": observer, "player-1": player}, self.protocol,
                    steps=2, timeout=2.0, manifest=manifest,
                    manifest_path=Path(directory) / "evidence.json",
                )
            self.assertTrue(manifest["progression_capture"]["ended_during_capture"])
            self.assertFalse(manifest["progression_capture"]["requested_steps_completed"])
            self.assertFalse(manifest["gates"]["progression_capture"]["passed"])
            self.assertEqual(manifest["gates"]["progression_capture"]["sample_count"], 1)

    def test_progression_requires_two_bounded_steps_and_exact_roles(self):
        with tempfile.TemporaryDirectory() as directory:
            manifest = {"protocol_exchanges": [], "gates": {}}
            path = Path(directory) / "evidence.json"
            for steps in (1, 1001):
                with self.subTest(steps=steps), self.assertRaises(ValueError):
                    capture_single_player_progression(
                        {"observer": QueuedFakeSocket([]), "player-1": QueuedFakeSocket([])},
                        self.protocol, steps=steps, timeout=2.0,
                        manifest=manifest, manifest_path=path,
                    )
            with self.assertRaises(ValueError):
                capture_single_player_progression(
                    {"observer": QueuedFakeSocket([])}, self.protocol,
                    steps=2, timeout=2.0, manifest=manifest, manifest_path=path,
                )


class PostJoinObservationCaptureTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        from s2clientprotocol import sc2api_pb2
        cls.protocol = sc2api_pb2

    def response_bytes(self, role, payload):
        response = self.protocol.Response()
        if payload == "game_info":
            info = response.game_info
            info.map_name = "ProbeMap"
            player = info.player_info.add()
            player.player_id = 1
            player.type = self.protocol.Participant
        else:
            observation = response.observation.observation
            observation.game_loop = 0
            observation.raw_data.SetInParent()
            unit = observation.raw_data.units.add()
            unit.tag = 123
            unit.unit_type = 45
            unit.owner = 1
            unit.display_type = 1
            unit.alliance = 1
        return response.SerializeToString()

    def test_captures_game_info_and_fog_respecting_raw_observations(self):
        connections = {
            role: QueuedFakeSocket([
                self.response_bytes(role, "game_info"),
                self.response_bytes(role, "observation"),
            ])
            for role in ("observer", "player-1", "player-2")
        }
        manifest = {"protocol_exchanges": [], "gates": {}}
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "evidence.json"
            result = capture_post_join_observations(
                connections, self.protocol, timeout=2.0,
                manifest=manifest, manifest_path=path,
            )
            self.assertTrue(result["passed"])
            self.assertFalse(result["disable_fog_requested"])
            self.assertFalse(result["information_isolation_validated"])
            self.assertEqual(len(manifest["protocol_exchanges"]), 6)
            for role in ("observer", "player-1", "player-2"):
                self.assertEqual(result["roles"][role]["game_info"]["summary"]["map_name"], "ProbeMap")
                self.assertEqual(result["roles"][role]["observation"]["summary"]["unit_count"], 1)
                request = self.protocol.Request()
                request.ParseFromString(connections[role].sent[1])
                self.assertFalse(request.observation.disable_fog)
            persisted = json.loads(path.read_text(encoding="utf-8"))
            self.assertTrue(persisted["post_join_capture"]["passed"])
            self.assertEqual(persisted["post_join_capture"]["roles"]["observer"]["observation"]["summary"]["units"][0]["tag"], 123)

    def test_rejects_post_join_response_with_envelope_error(self):
        connections = {}
        for role in ("observer", "player-1", "player-2"):
            info = self.protocol.Response()
            info.game_info.map_name = "ProbeMap"
            info.error.append("synthetic SC2API envelope error")
            observation = self.protocol.Response()
            observation.observation.observation.game_loop = 0
            observation.observation.observation.raw_data.SetInParent()
            connections[role] = QueuedFakeSocket([
                info.SerializeToString(), observation.SerializeToString(),
            ])
        manifest = {"protocol_exchanges": [], "gates": {}}
        with tempfile.TemporaryDirectory() as directory:
            with self.assertRaisesRegex(RuntimeError, "GameInfo response gate"):
                capture_post_join_observations(
                    connections, self.protocol, timeout=2.0,
                    manifest=manifest, manifest_path=Path(directory) / "evidence.json",
                )
        gate = manifest["gates"]["observer_game_info"]
        self.assertFalse(gate["passed"])
        self.assertEqual(gate["envelope_errors"], ["synthetic SC2API envelope error"])
        self.assertEqual(len(manifest["protocol_exchanges"]), 1)

    def test_rejects_observation_without_raw_data(self):
        connections = {}
        for role in ("observer", "player-1", "player-2"):
            info = self.protocol.Response()
            info.game_info.map_name = "ProbeMap"
            observation = self.protocol.Response()
            observation.observation.observation.game_loop = 0
            connections[role] = QueuedFakeSocket([
                info.SerializeToString(), observation.SerializeToString(),
            ])
        manifest = {"protocol_exchanges": [], "gates": {}}
        with tempfile.TemporaryDirectory() as directory:
            with self.assertRaisesRegex(RuntimeError, "raw Observation"):
                capture_post_join_observations(
                    connections, self.protocol, timeout=2.0,
                    manifest=manifest, manifest_path=Path(directory) / "evidence.json",
                )
            self.assertFalse(manifest["gates"]["observer_observation"]["passed"])
            self.assertEqual(len(manifest["protocol_exchanges"]), 2)



if __name__ == "__main__":
    unittest.main()
