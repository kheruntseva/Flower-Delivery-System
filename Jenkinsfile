pipeline {
    agent any
    options {
        skipDefaultCheckout()
        disableConcurrentBuilds()
        timeout(time: 25, unit: 'MINUTES')
    }

    stages {
        stage('Checkout') {
            steps {
                checkout scm
                bat 'git log -1 --oneline'
            }
        }
        stage('Restore') {
            steps {
                bat 'dotnet --version'
                bat 'dotnet restore FlowerDelivery.sln'
            }
        }
        stage('Build') {
            steps {
                bat 'dotnet build FlowerDelivery.sln -c Release --no-restore'
            }
        }
        stage('Test') {
            steps {
                bat 'powershell -NoProfile -File ci/test.ps1'
            }
            post {
                always {
                    archiveArtifacts artifacts: 'TestResults/*.trx', allowEmptyArchive: true
                }
            }
        }
        stage('Package') {
            steps {
                script {
                    env.IMAGE = "flower-delivery-server:${env.BUILD_NUMBER}-${env.GIT_COMMIT.take(12)}"
                }
                bat 'docker build -t %IMAGE% .'
                bat 'docker image inspect %IMAGE% --format "{{.Id}} {{.RepoTags}}"'
            }
        }
        stage('Deploy') {
            steps {
                bat 'powershell -NoProfile -File ci/deploy.ps1 %IMAGE%'
            }
        }
    }
}
