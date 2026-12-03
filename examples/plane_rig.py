import os

from ucl_open_freeing_vision_benchmark.rig import (
    UclOpenFreeingVisionPlaneBenchmarkModel,
    CalibratedSpinnakerCamera,
    ArucoCalibration
)
from open_rigs.devices.behavior_board import BehaviorBoard, CameraTriggerController
from open_rigs.video import SpinnakerCamera
from open_rigs.vision import Screen
from open_rigs.core import Vector3

trigger_frequency = 300

rig = UclOpenFreeingVisionPlaneBenchmarkModel(
    root_path="../temp_data",
    screen = Screen(
        window_width=1920,
        window_height=1080,
        target_render_frequency=360,
        target_update_frequency=360,
        display_index=0
    ),
    aruco_1=ArucoCalibration(aruco_size=0.04, offset=Vector3(x=0.0, y=-0.1, z=0.0)),
    aruco_2=ArucoCalibration(aruco_size=0.04, offset=Vector3(x=-0.0, y=0.0, z=0.0)),
    camera=CalibratedSpinnakerCamera(
        calibration_file="intrinsics/camera_25170682/2026-11-20/2026-11-20T15-30-35_intrinsics.yml",
        serial_number="25170682",
        trigger_frequency=trigger_frequency,
        exposure_time=9208,
        binning=2
    ),
    monitor_camera=SpinnakerCamera(
        serial_number="25224819",
        trigger_frequency=350,
        exposure_time=2500,
        binning=2
    ),
    behavior_board=BehaviorBoard(
        port_name="COM4"
    ),
    camera_controller=CameraTriggerController(
        trigger0_frequency=trigger_frequency,
        trigger1_frequency=350,
    )
)

def main(path_seed: str = "./local/PlaneRig.json"):
    os.makedirs(os.path.dirname(path_seed), exist_ok=True)
    models = [rig]

    for model in models:
        with open(path_seed.format(schema=model.__class__.__name__), "w", encoding="utf-8") as f:
            f.write(model.model_dump_json(indent=2, by_alias=True))


if __name__ == "__main__":
    main()