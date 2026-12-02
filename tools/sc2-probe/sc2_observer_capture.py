"""Observer WebSocket lifecycle for authoritative terminal/replay evidence.

This is an opt-in probe helper, not the production C# match host. It deliberately
keeps replay bytes out of JSON manifests and delegates semantic checks to the
existing protobuf adapters and bounded persistence primitive.
"""
from __future__ import annotations

import base64
import time
from datetime import datetime, timezone
from pathlib import Path
from typing import Any, Callable, Iterable, Mapping

from sc2_evidence_capture import persist_bounded_replay
from sc2_observer_evidence import (
    extract_observer_terminal_results,
    extract_replay_info,
)


class ObserverCaptureError(RuntimeError):
    """Stable failure for observer transport/lifecycle capture."""


def _exchange(
    connection: Any, request: Any, response: Any, timeout: float
) -> tuple[Any, dict[str, Any]]:
    """Perform one FIFO-correlated request and retain its exact protobuf bytes."""
    request_type = request.WhichOneof("request")
    if not request_type:
        raise ObserverCaptureError("SC2 observer request has no payload")
    request_bytes = request.SerializeToString()
    connection.settimeout(timeout)
    sent_utc = datetime.now(timezone.utc).isoformat()
    connection.send_binary(request_bytes)
    response_frame = connection.recv()
    received_utc = datetime.now(timezone.utc).isoformat()
    if isinstance(response_frame, str):
        response_bytes = response_frame.encode("utf-8")
        response_frame_type = "text"
        response_payload_encoding = "utf-8"
    elif isinstance(response_frame, (bytes, bytearray, memoryview)):
        response_bytes = bytes(response_frame)
        response_frame_type = "binary"
        response_payload_encoding = "raw"
    else:
        raise TypeError(
            f"Unsupported WebSocket response frame type: {type(response_frame).__name__}"
        )
    parse_error = None
    try:
        response.ParseFromString(response_bytes)
    except Exception as exc:
        parse_error = f"{type(exc).__name__}: {exc}"
    response_type = response.WhichOneof("response") if parse_error is None else None
    request_id = request.id if request.HasField("id") else None
    response_id = response.id if parse_error is None and response.HasField("id") else None
    event = {
        "transport": "websocket",
        "response_frame_type": response_frame_type,
        "response_payload_encoding": response_payload_encoding,
        "request_id": request_id,
        "response_id": response_id,
        "request_type": request_type,
        "response_type": response_type,
        "response_parse_succeeded": parse_error is None,
        "response_parse_error": parse_error,
        "sent_utc": sent_utc,
        "received_utc": received_utc,
        "correlation": "one outstanding request per connection; responses consumed in FIFO order",
        "request_protobuf_base64": base64.b64encode(request_bytes).decode("ascii"),
        "response_payload_base64": base64.b64encode(response_bytes).decode("ascii"),
        # Compatibility alias: this is the frame payload, not WebSocket framing.
        "response_protobuf_base64": base64.b64encode(response_bytes).decode("ascii"),
    }
    return response, event


def capture_observer_terminal_replay(
    connection: Any,
    sc2api_pb2: Any,
    *,
    expected_player_ids: Iterable[int],
    expected_map: str,
    expected_game_version: str,
    ended_status: int,
    undecided_result: int,
    accepted_results: Iterable[int],
    replay_path: str | Path,
    max_replay_bytes: int = 512 * 1024 * 1024,
    timeout_seconds: float = 300.0,
    request_timeout: float = 10.0,
    poll_interval: float = 1.0,
    cancelled: Callable[[], bool] | None = None,
    exchange_recorder: Callable[[dict[str, Any]], None] | None = None,
    monotonic: Callable[[], float] = time.monotonic,
    sleep: Callable[[float], None] = time.sleep,
) -> dict[str, Any]:
    """Poll the independent observer to Ended, save a bounded replay, and cross-check it.

    The caller supplies the observer connection and exact assignment metadata.
    No participant stdout or runner result marker is consulted.
    """
    if timeout_seconds <= 0 or request_timeout <= 0 or poll_interval < 0:
        raise ValueError("Observer capture timeouts must be positive and poll interval non-negative")
    deadline = monotonic() + timeout_seconds
    expected_ids = tuple(expected_player_ids)
    accepted = tuple(accepted_results)
    terminal_response = None
    observations = 0
    protocol_exchanges: list[dict[str, Any]] = []

    def bounded_request_timeout(stage: str) -> float:
        if cancelled is not None and cancelled():
            raise ObserverCaptureError(f"SC2 observer capture was cancelled before {stage}")
        remaining = deadline - monotonic()
        if remaining <= 0:
            raise ObserverCaptureError(f"Timed out before {stage}")
        return min(request_timeout, remaining)

    while terminal_response is None:
        if cancelled is not None and cancelled():
            raise ObserverCaptureError("SC2 observer capture was cancelled")
        remaining = deadline - monotonic()
        if remaining <= 0:
            raise ObserverCaptureError("Timed out waiting for observer Status.Ended")
        request = sc2api_pb2.Request()
        request.observation.disable_fog = False
        response, exchange = _exchange(
            connection, request, sc2api_pb2.Response(),
            min(request_timeout, remaining),
        )
        exchange["stage"] = "terminal-observation"
        protocol_exchanges.append(exchange)
        if exchange_recorder is not None:
            exchange_recorder(exchange)
        observations += 1
        if exchange.get("response_parse_error") is not None:
            raise ObserverCaptureError(
                f"Observer Observation response could not be parsed: {exchange['response_parse_error']}"
            )
        if response.WhichOneof("response") != "observation":
            raise ObserverCaptureError("Observer returned a non-Observation response while polling")
        if list(getattr(response, "error", ())):
            raise ObserverCaptureError("Observer Observation response contains SC2API errors")
        if not response.HasField("status"):
            raise ObserverCaptureError("Observer Observation response omitted lifecycle status")
        if response.status == ended_status:
            terminal_response = response
        elif response.status is None:
            raise ObserverCaptureError("Observer lifecycle status is invalid")
        else:
            remaining = deadline - monotonic()
            if remaining <= 0:
                raise ObserverCaptureError("Timed out waiting for observer Status.Ended")
            sleep(min(poll_interval, remaining))

    terminal = extract_observer_terminal_results(
        terminal_response,
        ended_status=ended_status,
        expected_player_ids=expected_ids,
        undecided_result=undecided_result,
        accepted_results=accepted,
    )
    terminal_by_id = {
        row["player_id"]: row["result"]
        for row in terminal["participant_results"]
    }

    save_request = sc2api_pb2.Request()
    save_request.save_replay.SetInParent()
    save_response, save_exchange = _exchange(
        connection, save_request, sc2api_pb2.Response(),
        bounded_request_timeout("SaveReplay"),
    )
    save_exchange["stage"] = "save-replay"
    protocol_exchanges.append(save_exchange)
    if exchange_recorder is not None:
        exchange_recorder(save_exchange)
    if save_exchange.get("response_parse_error") is not None:
        raise ObserverCaptureError(
            f"SC2API SaveReplay response could not be parsed: {save_exchange['response_parse_error']}"
        )
    if save_response.WhichOneof("response") != "save_replay":
        raise ObserverCaptureError("SC2API did not return SaveReplay for the observer request")
    if list(getattr(save_response, "error", ())):
        raise ObserverCaptureError("SC2API SaveReplay response contains errors")
    if not save_response.HasField("save_replay"):
        raise ObserverCaptureError("SC2API SaveReplay response payload is missing")
    replay_bytes = bytes(save_response.save_replay.data)
    if not replay_bytes:
        raise ObserverCaptureError("SC2API SaveReplay returned empty replay bytes")
    if len(replay_bytes) > max_replay_bytes:
        raise ObserverCaptureError(
            f"SC2 replay is {len(replay_bytes)} bytes; limit is {max_replay_bytes}"
        )
    replay_artifact = persist_bounded_replay(
        replay_bytes, replay_path, max_bytes=max_replay_bytes, cancelled=cancelled
    )

    info_request = sc2api_pb2.Request()
    info_request.replay_info.replay_data = replay_bytes
    info_response, info_exchange = _exchange(
        connection, info_request, sc2api_pb2.Response(),
        bounded_request_timeout("ReplayInfo"),
    )
    info_exchange["stage"] = "replay-info"
    protocol_exchanges.append(info_exchange)
    if exchange_recorder is not None:
        exchange_recorder(info_exchange)
    if info_exchange.get("response_parse_error") is not None:
        raise ObserverCaptureError(
            f"SC2API ReplayInfo response could not be parsed: {info_exchange['response_parse_error']}"
        )
    replay_info = extract_replay_info(
        info_response,
        expected_map=expected_map,
        expected_game_version=expected_game_version,
        terminal_results=terminal_by_id,
    )
    return {
        "passed": True,
        "observer_observation_count": observations,
        "terminal_results": terminal,
        "replay_artifact": replay_artifact,
        "replay_info": replay_info,
        "protocol_exchanges": protocol_exchanges,
        "raw_replay_in_manifest": False,
    }
