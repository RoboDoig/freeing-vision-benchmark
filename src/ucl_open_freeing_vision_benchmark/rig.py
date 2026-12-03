from typing import Literal, Dict
from pydantic import Field, computed_field, BaseModel
import math

from open_rigs.core.rig import Rig
from open_rigs.core import Vector3
from open_rigs.devices.behavior_board import BehaviorBoard, CameraTriggerController
from open_rigs.video import SpinnakerCamera
from open_rigs.vision import Screen
from swc.aeon.schema import BaseSchema

from ucl_open_freeing_vision_benchmark import __semver__

class CalibratedSpinnakerCamera(SpinnakerCamera):
    calibration_file: str

class ArucoCalibration(BaseSchema):
    aruco_size: float = Field(description="The physical size of the aruco marker in meters", default=0.1)
    aspect_width: int = Field(description="The width of the display aspect ratio", default=16)
    aspect_height: int = Field(description="The height of the display aspect ration", default=9)
    screen_diagonal: float = Field(description="The diagonal of the viewable part of the screen/monitor in meters", default=0.684784)
    offset: Vector3 = Field(description="The offset of the aruco marker in meters", default=Vector3(x=0.0, y=0.0, z=0.0))
    
    @computed_field
    @property
    def scale_factor(self) -> float:
        return math.sqrt(self.aspect_width**2 + self.aspect_height**2)
    
    @computed_field
    @property
    def view_width(self) -> float:
        return self.screen_diagonal * self.aspect_width / self.scale_factor
    
    @computed_field
    @property
    def view_height(self) -> float:
        return self.screen_diagonal * self.aspect_height / self.scale_factor
    
    @computed_field
    @property
    def extent_x(self) -> float:
        return self.aruco_size / self.view_width * 2
    
    @computed_field
    @property
    def extent_y(self) -> float:
        return self.aruco_size / self.view_height * 2

    @computed_field
    @property
    def offset_x(self) -> float:
        return self.offset.x / self.view_height * 2

    @computed_field
    @property
    def offset_y(self) -> float:
        return self.offset.y / self.view_height * 2

class UclOpenFreeingVisionBenchmarkRig(Rig):
    version: Literal[__semver__] = __semver__
    screen: Screen
    aruco_calibration_subject: ArucoCalibration
    aruco_calibration_screen: ArucoCalibration
    track_shape_scale: float
    behavior_board: BehaviorBoard
    subject_camera: CalibratedSpinnakerCamera
    track_camera: CalibratedSpinnakerCamera

class UclOpenFreeingVisionBenchmarkRigDebugModel(BaseSchema):
    version: Literal[__semver__] = __semver__
    screen: Screen
    aruco_1: ArucoCalibration
    aruco_2: ArucoCalibration
    intrinsics_calibration: str

class UclOpenFreeingVisionPlaneBenchmarkModel(BaseSchema):
    version: Literal[__semver__] = __semver__
    screen: Screen
    aruco_1: ArucoCalibration
    aruco_2: ArucoCalibration
    camera: CalibratedSpinnakerCamera
    monitor_camera: SpinnakerCamera
    behavior_board: BehaviorBoard
    camera_controller: CameraTriggerController