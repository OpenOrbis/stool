cmake_minimum_required(VERSION 3.8...4.0)

project(stubtool NONE)


add_custom_target(
    ${PROJECT_NAME}
    COMMAND dotnet build "${PROJECT_SOURCE_DIR}/stubtool.sln" --configuration Release
    WORKING_DIRECTORY ${PROJECT_SOURCE_DIR}
    COMMENT "Building stubtool with dotnet build..."
)